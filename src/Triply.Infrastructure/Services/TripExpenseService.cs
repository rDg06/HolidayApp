using Microsoft.EntityFrameworkCore;
using Triply.Application;
using Triply.Application.Services;
using Triply.Application.Validation;
using Triply.Domain.Entities;
using Triply.Domain.Money;
using Triply.Infrastructure.Persistence;

namespace Triply.Infrastructure.Services;

internal sealed class TripExpenseService(TriplyDbContext db, TripAccess access, IExchangeRates rates) : ITripExpenseService
{
    private const string CannotEdit = "Só podes ver esta viagem. Pede a quem a criou que te deixe editar.";
    private const string NotInTrip = "Quem pagou e quem divide têm de ser pessoas da viagem.";

    public async Task<TripExpensesDto?> GetAsync(Guid tripId, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(tripId, ct);
        return trip is null ? null : await LoadAsync(trip, role, ct);
    }

    public Task<ServiceResult<TripExpensesDto>> AddAsync(Guid tripId, SaveExpenseRequest request, CancellationToken ct = default) =>
        ChangeAsync(tripId, async trip =>
        {
            if (await db.TripExpenses.CountAsync(e => e.TripId == tripId, ct) >= ExpenseValidator.MaxExpenses)
                return ServiceResult<TripExpensesDto>.Invalid($"Não podes ter mais de {ExpenseValidator.MaxExpenses} despesas numa viagem.");

            var expense = new TripExpense { TripId = tripId, CreatedById = access.Me, Currency = "" };
            db.TripExpenses.Add(expense);
            return await ApplyAsync(trip, expense, request, ct);
        }, ct);

    public Task<ServiceResult<TripExpensesDto>> UpdateAsync(Guid tripId, Guid expenseId, SaveExpenseRequest request, CancellationToken ct = default) =>
        ChangeAsync(tripId, async trip =>
            await db.TripExpenses.FirstOrDefaultAsync(e => e.Id == expenseId && e.TripId == tripId, ct) is { } expense
                ? await ApplyAsync(trip, expense, request, ct)
                : ServiceResult<TripExpensesDto>.NotFound, ct);

    public Task<ServiceResult<TripExpensesDto>> DeleteAsync(Guid tripId, Guid expenseId, CancellationToken ct = default) =>
        ChangeAsync(tripId, async _ =>
            await db.TripExpenses.Where(e => e.Id == expenseId && e.TripId == tripId).ExecuteDeleteAsync(ct) > 0
                ? null
                : ServiceResult<TripExpensesDto>.NotFound, ct);

    public async Task<ServiceResult<TripExpensesDto>> FillRatesAsync(Guid tripId, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(tripId, ct);
        if (trip is null)
            return ServiceResult<TripExpensesDto>.NotFound;
        if (role is not (TripRole.Owner or TripRole.Editor))
            return ServiceResult<TripExpensesDto>.Forbidden(CannotEdit);

        // As taxas pedem-se antes de bloquear a viagem: o serviço externo pode demorar
        var currency = trip.Currency;
        var wanted = await db.TripExpenses.Where(e => e.TripId == tripId && e.Rate == null && e.Currency != currency)
            .Select(e => new { e.Currency, e.Date }).Distinct().ToListAsync(ct);
        var found = new Dictionary<(string, DateOnly?), decimal>();
        var until = DateTime.UtcNow.AddSeconds(20);
        foreach (var day in wanted.GroupBy(w => w.Date))
        {
            if (DateTime.UtcNow > until)
                break; // o que faltar fica para a próxima vez
            foreach (var item in day)
                if (await rates.GetAsync(item.Currency, currency, item.Date, ct) is { } rate)
                    found[(item.Currency, item.Date)] = rate.Rate;
        }

        return await ChangeAsync(tripId, async locked =>
        {
            // Entretanto alguém pode ter mudado a moeda da viagem: aquelas taxas já não serviam
            if (locked.Currency != currency)
                return null;
            foreach (var expense in await db.TripExpenses.Where(e => e.TripId == tripId && e.Rate == null && e.Currency != currency).ToListAsync(ct))
                if (found.TryGetValue((expense.Currency, expense.Date), out var rate))
                    expense.Rate = rate;
            return null;
        }, ct);
    }

    public Task<ServiceResult<TripExpensesDto>> AddPaymentAsync(Guid tripId, SavePaymentRequest request, CancellationToken ct = default) =>
        ChangeAsync(tripId, async trip =>
        {
            if (await db.TripPayments.CountAsync(p => p.TripId == tripId, ct) >= ExpenseValidator.MaxPayments)
                return ServiceResult<TripExpensesDto>.Invalid($"Não podes ter mais de {ExpenseValidator.MaxPayments} pagamentos numa viagem.");

            // Quem já saiu da viagem ainda pode ter contas por acertar
            var people = await TripPeople.KnownAsync(db, trip, ct);
            if (!people.TryGetValue(request.From, out var from) || !people.TryGetValue(request.To, out var to))
                return ServiceResult<TripExpensesDto>.Invalid(NotInTrip);

            db.TripPayments.Add(new TripPayment
            {
                TripId = tripId, FromId = from, ToId = to, Amount = Math.Round(request.Amount, 2), Date = request.Date, CreatedById = access.Me,
            });
            return null;
        }, ct);

    public Task<ServiceResult<TripExpensesDto>> DeletePaymentAsync(Guid tripId, Guid paymentId, CancellationToken ct = default) =>
        ChangeAsync(tripId, async _ =>
            await db.TripPayments.Where(p => p.Id == paymentId && p.TripId == tripId).ExecuteDeleteAsync(ct) > 0
                ? null
                : ServiceResult<TripExpensesDto>.NotFound, ct);

    public Task<ServiceResult<TripExpensesDto>> SetBudgetAsync(Guid tripId, ExpenseCategory category, SaveBudgetRequest request, CancellationToken ct = default) =>
        ChangeAsync(tripId, async _ =>
        {
            var budget = await db.TripBudgets.FirstOrDefaultAsync(b => b.TripId == tripId && b.Category == category, ct);
            var (amount, notes) = (Math.Round(request.Amount ?? 0, 2), Clean(request.Notes));
            if (amount == 0 && notes is null)
            {
                if (budget is not null)
                    db.TripBudgets.Remove(budget);
                return null;
            }

            if (budget is null)
                db.TripBudgets.Add(budget = new TripBudget { TripId = tripId, Category = category });
            (budget.Amount, budget.Notes) = (amount, notes);
            return null;
        }, ct);

    /// <summary>
    /// Faz uma alteração com a viagem bloqueada (a moeda dela não muda a meio), só para quem pode
    /// editar. <paramref name="change"/> devolve um erro, ou null se correu bem.
    /// </summary>
    private async Task<ServiceResult<TripExpensesDto>> ChangeAsync(Guid tripId, Func<Trip, Task<ServiceResult<TripExpensesDto>?>> change, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockTripAsync(tripId, ct);

        var (trip, role) = await access.FindAsync(tripId, ct);
        if (trip is null)
            return ServiceResult<TripExpensesDto>.NotFound;
        if (role is not (TripRole.Owner or TripRole.Editor))
            return ServiceResult<TripExpensesDto>.Forbidden(CannotEdit);

        if (await change(trip) is { } error)
            return error;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<TripExpensesDto>.Ok(await LoadAsync(trip, role, ct));
    }

    private async Task<ServiceResult<TripExpensesDto>?> ApplyAsync(Trip trip, TripExpense expense, SaveExpenseRequest request, CancellationToken ct)
    {
        Guid? paidBy = null;
        List<Guid> split = [];
        if (Clean(request.PaidBy) is { } payer)
        {
            // Quem participa na viagem, ou quem já estava nesta despesa (pode ter saído entretanto)
            var ids = (await TripPeople.ParticipantsAsync(db, trip, ct)).Concat(TripPeople.In([expense]));
            var people = (await TripPeople.UsernamesAsync(db, ids, ct)).ToDictionary(x => x.Value, x => x.Key);
            var names = (request.SplitBetween ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
            if (!people.TryGetValue(payer, out var payerId) || !names.All(people.ContainsKey))
                return ServiceResult<TripExpensesDto>.Invalid(NotInTrip);
            (paidBy, split) = (payerId, names.Select(n => people[n]).ToList());
        }

        (expense.PaidById, expense.SplitBetween) = (paidBy, split);
        expense.Category = request.Category;
        expense.Description = Clean(request.Description);
        expense.Amount = Math.Round(request.Amount, 2);
        expense.Currency = request.Currency;
        expense.Rate = request.Currency == trip.Currency || request.Rate is not { } rate ? null : Math.Round(rate, ExpenseValidator.RateDecimals);
        expense.Date = request.Date;
        return null;
    }

    private async Task<TripExpensesDto> LoadAsync(Trip trip, TripRole role, CancellationToken ct)
    {
        var expenses = await db.TripExpenses.AsNoTracking().Where(e => e.TripId == trip.Id)
            .OrderByDescending(e => e.Date).ThenByDescending(e => e.CreatedAtUtc)
            .ToListAsync(ct);
        var budget = await db.TripBudgets.AsNoTracking().Where(b => b.TripId == trip.Id).ToListAsync(ct);

        // Quem só vê a viagem por ser pública recebe os valores, para os totais, mas não o que se
        // comprou, quando nem quem pagou
        if (role == TripRole.PublicViewer)
        {
            return new TripExpensesDto(
                [.. budget.Select(b => new BudgetDto(b.Category, b.Amount, null))],
                [.. expenses.Select(e => new ExpenseDto(e.Id, e.Category, null, e.Amount, e.Currency, e.Rate, e.AmountIn(trip.Currency), null, null))],
                []);
        }

        var lodgings = await db.TripAccommodations.AsNoTracking().Where(a => a.TripId == trip.Id && a.PaidById != null && a.Price > 0).ToListAsync(ct);
        var bookings = await db.TripBookings.AsNoTracking().Where(b => b.TripId == trip.Id && b.PaidById != null && b.Price > 0).ToListAsync(ct);
        var payments = await db.TripPayments.AsNoTracking().Where(p => p.TripId == trip.Id)
            .OrderByDescending(p => p.Date).ThenByDescending(p => p.CreatedAtUtc).ToListAsync(ct);

        // As despesas sem taxa de câmbio ou sem quem pagou não entram nas contas
        var costs = expenses.Select(e => (Cost: (ISharedCost)e, Amount: e.AmountIn(trip.Currency)))
            .Concat(lodgings.Select(l => (Cost: (ISharedCost)l, Amount: l.Price)))
            .Concat(bookings.Select(b => (Cost: (ISharedCost)b, Amount: b.Price)))
            .Where(x => x is { Amount: > 0, Cost.PaidById: not null })
            .Select(x => new SharedCost(x.Amount!.Value, x.Cost.PaidById!.Value, x.Cost.SplitBetween));
        var balances = GroupAccounts.Balances(costs, payments.Select(p => new Transfer(p.FromId, p.ToId, p.Amount)));

        var participants = await TripPeople.ParticipantsAsync(db, trip, ct);
        var former = TripPeople.In(expenses).Concat(balances.Select(b => b.Person)).Distinct().Except(participants).ToList();
        var people = await access.PeopleAsync(participants.Concat(former), ct);
        PersonDto Person(Guid id) => people.GetValueOrDefault(id) ?? TripPeople.Deleted(id);

        return new TripExpensesDto(
            [.. budget.Select(b => new BudgetDto(b.Category, b.Amount, b.Notes))],
            [.. expenses.OrderBy(e => e.Date is null).Select(e => new ExpenseDto(e.Id, e.Category, e.Description, e.Amount, e.Currency, e.Rate,
                e.AmountIn(trip.Currency), e.Date, e.PaidById is { } id ? Person(id) : null)
                { SplitBetween = [.. e.SplitBetween.Select(x => Person(x).Username)] })],
            [.. participants.Select(Person)])
        {
            Former = [.. former.Select(Person)],
            Balances = [.. balances.OrderByDescending(b => b.Balance).ThenByDescending(b => b.Paid).Select(b => new BalanceDto(Person(b.Person), b.Paid, b.Share, b.Balance))],
            Debts = [.. GroupAccounts.Settle(balances).Select(t => new DebtDto(Person(t.From), Person(t.To), t.Amount))],
            Payments = [.. payments.Select(p => new PaymentDto(p.Id, Person(p.FromId), Person(p.ToId), p.Amount, p.Date))],
        };
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
