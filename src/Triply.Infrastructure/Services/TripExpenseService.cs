using Microsoft.EntityFrameworkCore;
using Triply.Application;
using Triply.Application.Services;
using Triply.Application.Validation;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;

namespace Triply.Infrastructure.Services;

internal sealed class TripExpenseService(TriplyDbContext db, TripAccess access) : ITripExpenseService
{
    private const string CannotEdit = "Só podes ver esta viagem. Pede a quem a criou que te deixe editar.";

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
        if (Clean(request.PaidBy) is { } username)
        {
            // Quem participa na viagem, ou quem já lá estava como pagador (pode ter saído entretanto)
            var ids = await ParticipantIdsAsync(trip, ct);
            if (expense.PaidById is { } previous)
                ids.Add(previous);
            var people = await access.PeopleAsync(ids, ct);
            paidBy = people.Where(p => p.Value.Username == username).Select(p => (Guid?)p.Key).FirstOrDefault();
            if (paidBy is null)
                return ServiceResult<TripExpensesDto>.Invalid("Quem pagou tem de ser uma das pessoas da viagem.");
        }

        expense.PaidById = paidBy;
        expense.Category = request.Category;
        expense.Description = Clean(request.Description);
        expense.Amount = Math.Round(request.Amount, 2);
        expense.Currency = request.Currency;
        expense.Rate = request.Currency == trip.Currency || request.Rate is not { } rate ? null : Math.Round(rate, ExpenseValidator.RateDecimals);
        expense.Date = request.Date;
        return null;
    }

    private async Task<List<Guid>> ParticipantIdsAsync(Trip trip, CancellationToken ct) =>
        [trip.UserId, .. await db.TripMembers.Where(m => m.TripId == trip.Id).OrderBy(m => m.AddedAtUtc).Select(m => m.UserId).ToListAsync(ct)];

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

        var participants = await ParticipantIdsAsync(trip, ct);
        var people = await access.PeopleAsync(participants.Concat(expenses.Where(e => e.PaidById is not null).Select(e => e.PaidById!.Value)), ct);
        return new TripExpensesDto(
            [.. budget.Select(b => new BudgetDto(b.Category, b.Amount, b.Notes))],
            [.. expenses.OrderBy(e => e.Date is null).Select(e => new ExpenseDto(e.Id, e.Category, e.Description, e.Amount, e.Currency, e.Rate,
                e.AmountIn(trip.Currency), e.Date, e.PaidById is { } id ? people.GetValueOrDefault(id) : null))],
            [.. participants.Where(people.ContainsKey).Select(id => people[id])]);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
