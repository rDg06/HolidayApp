using Triply.Domain.Entities;
using Triply.Domain.Holidays;
using Triply.Infrastructure.Persistence;
using Triply.Application;
using Triply.Domain.Calendar;
using Triply.Application.Validation;
using Microsoft.EntityFrameworkCore;

namespace Triply.Infrastructure.Services;

internal sealed class VacationPlanService(
    TriplyDbContext db,
    TripAccess access,
    IHolidayProvider holidayProvider) : IVacationPlanService
{
    public async Task<IReadOnlyList<VacationSummaryDto>> GetVacationsAsync(CancellationToken ct = default)
    {
        // As minhas e aquelas a que me adicionaram
        var me = access.Me;
        var added = await db.TripMembers.AsNoTracking()
            .Where(m => m.UserId == me)
            .ToDictionaryAsync(m => m.TripId, m => m.CanEdit, ct);
        var addedIds = added.Keys.ToList();

        var vacations = await db.Trips.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.UserId == me || addedIds.Contains(e.Id))
            .OrderBy(e => e.StartDate)
            .ToListAsync(ct);

        if (vacations.Count == 0)
            return [];

        var ids = vacations.Select(e => e.Id).ToList();
        var plans = await TripPlans.LoadAsync(db, ids, ct);

        var expenses = (await db.TripExpenses.AsNoTracking().Where(x => ids.Contains(x.TripId)).ToListAsync(ct)).ToLookup(x => x.TripId);
        var budgets = await db.TripBudgets.Where(b => ids.Contains(b.TripId))
            .GroupBy(b => b.TripId)
            .Select(g => new { g.Key, Total = g.Sum(b => b.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Total, ct);

        // Quantas pessoas tem cada viagem, e de quem são as partilhadas
        var peopleCount = await db.TripMembers.AsNoTracking()
            .Where(m => ids.Contains(m.TripId))
            .GroupBy(m => m.TripId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var owners = await access.PeopleAsync(vacations.Where(e => e.UserId != me).Select(e => e.UserId), ct);

        // Os feriados de todos esses anos, para contar os dias úteis
        var options = (await db.GetSettingsOrDefaultAsync(ct)).ToHolidayOptions();
        var holidayDates = Enumerable.Range(vacations.Min(e => e.StartDate.Year),
                                            vacations.Max(e => e.EndDate.Year) - vacations.Min(e => e.StartDate.Year) + 1)
            .SelectMany(year => holidayProvider.GetHolidays(year, options))
            .Select(h => h.Date)
            .ToHashSet();

        var covers = new Dictionary<Guid, CoverDto?>();
        foreach (var trip in vacations)
            covers[trip.Id] = await access.CoverAsync(trip, ct);

        return vacations.Select(e =>
        {
            var plan = plans.GetValueOrDefault(e.Id) ?? new VacationPlanDto();

            return new VacationSummaryDto(
                e.Id,
                e.Title,
                e.StartDate,
                e.EndDate,
                WorkdayCalculator.CountWorkdays(e.StartDate, e.EndDate, holidayDates),
                e.Destination,
                plan.Bookings.Count + plan.Lodgings.Count(),
                plan.Places.Count(p => p is { IsVisit: true, HasLocation: true }),
                plan.Places.Count(p => p is { IsVisit: true, HasLocation: true, Visited: true }),
                plan.Tasks.Count,
                plan.Tasks.Count(t => t.Done),
                budgets.GetValueOrDefault(e.Id),
                expenses[e.Id].Sum(x => x.AmountIn(e.Currency) ?? 0) + plan.BookingsTotal(),
                MapPoints(plan, e.Destination ?? e.Title),
                e.UserId == me ? TripRole.Owner : added[e.Id] ? TripRole.Editor : TripRole.Viewer,
                e.UserId == me ? null : owners.GetValueOrDefault(e.UserId) ?? TripAccess.Unknown,
                peopleCount.GetValueOrDefault(e.Id),
                e.IsPublic,
                e.Currency,
                covers[e.Id],
                Landscapes.For(e.Landscape, e.Destination ?? e.Title, e.CountryCode),
                e.CountryCode);
        }).ToList();
    }

    /// <summary>
    /// Os pontos da viagem no mapa "Onde já estive": cada alojamento (uma viagem por várias cidades
    /// tem vários) ou, sem alojamento, o centro dos locais marcados. Sem locais fica vazio e o
    /// browser procura o destino pelo nome.
    /// </summary>
    private static List<MapPointDto> MapPoints(VacationPlanDto plan, string name)
    {
        var located = plan.Places.Where(p => p.HasLocation).ToList();
        var lodgings = located
            .Where(p => p.IsLodging)
            .OrderBy(p => p.Date ?? DateOnly.MaxValue)
            .Select(p => new MapPointDto(p.Name, p.Latitude!.Value, p.Longitude!.Value))
            .DistinctBy(p => (Math.Round(p.Latitude, 3), Math.Round(p.Longitude, 3)))
            .ToList();
        if (lodgings.Count > 0)
            return lodgings;

        return located.Count == 0
            ? []
            : [new MapPointDto(name, located.Average(p => p.Latitude!.Value), located.Average(p => p.Longitude!.Value))];
    }

    public async Task<VacationPlanDto?> GetPlanAsync(Guid tripId, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(tripId, ct);
        if (trip is null)
            return null;

        var plan = (await TripPlans.LoadAsync(db, [tripId], ct)).GetValueOrDefault(tripId) ?? new VacationPlanDto { Version = 0 };

        // Com a referência de uma reserva (voo, hotel) dá para a mudar ou cancelar: quem só vê a
        // viagem por ser pública não a recebe, nem a morada do alojamento, nem quem
        // pagou ou quem faz cada tarefa.
        if (role == TripRole.PublicViewer)
        {
            foreach (var booking in plan.Bookings)
                (booking.Reference, booking.PaidBy, booking.SplitBetween) = (null, null, []);
            foreach (var lodging in plan.Lodgings)
                (lodging.Reference, lodging.Address, lodging.PaidBy, lodging.SplitBetween) = (null, null, null, []);
            foreach (var task in plan.Tasks)
                task.AssignedTo = null;
        }

        return plan;
    }

    public async Task<SavePlanResult> SavePlanAsync(Guid tripId, VacationPlanDto plan, CancellationToken ct = default)
    {
        // Um de cada vez por viagem: senão, dois "Guardar" ao mesmo tempo misturavam as atividades
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockTripAsync(tripId, ct);

        var (trip, role) = await access.FindAsync(tripId, ct);
        if (trip is null)
            return SavePlanResult.NotFound;

        // O dono e quem foi adicionado com "pode editar"
        if (role is not (TripRole.Owner or TripRole.Editor))
            return SavePlanResult.ViewOnly;

        // Os dias das reservas e dos locais têm de caber nas datas da viagem
        var errors = VacationPlanValidator.Validate(plan, trip.StartDate, trip.EndDate);
        if (errors.Count > 0)
            return SavePlanResult.Invalid(errors);

        // Outra pessoa guardou depois de este plano ser aberto: não lhe apagar as alterações
        var savedAt = await db.VacationPlans.IgnoreQueryFilters().Where(p => p.TripId == tripId).Select(p => (DateTime?)p.UpdatedAtUtc).FirstOrDefaultAsync(ct);
        if (plan.Version is { } version && version != VersionOf(savedAt))
            return SavePlanResult.Outdated;

        var clean = Normalise(plan, trip);

        var people = await TripPeople.KnownAsync(db, trip, ct);
        var named = clean.Bookings.SelectMany(b => b.SplitBetween.Append(b.PaidBy))
            .Concat(clean.Lodgings.SelectMany(l => l.SplitBetween.Append(l.PaidBy)));
        if (named.Any(name => name is not null && !people.ContainsKey(name)))
            return SavePlanResult.Invalid(new Dictionary<string, string[]> { [nameof(plan.Bookings)] = ["Quem pagou uma reserva e quem a divide têm de ser pessoas da viagem."] });

        // Só quem está na viagem faz tarefas. Quem saiu entretanto deixa-as sem responsável, em vez de impedir de guardar
        var participants = (await TripPeople.ParticipantsAsync(db, trip, ct)).ToHashSet();
        foreach (var task in clean.Tasks)
            if (task.AssignedTo is not null && !(people.TryGetValue(task.AssignedTo, out var id) && participants.Contains(id)))
                task.AssignedTo = null;

        var now = DateTime.UtcNow;
        await TripPlans.StoreAsync(db, trip, clean, people, now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        clean.Version = VersionOf(now);
        return SavePlanResult.Saved(clean);
    }

    /// <summary>
    /// Milissegundos desde 1970 (0 se nunca foi guardado). Cabem num número do JavaScript sem
    /// arredondar, ao contrário dos "ticks" do .NET.
    /// </summary>
    internal static long VersionOf(DateTime? savedAtUtc) =>
        savedAtUtc is { } at ? (at.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond : 0;

    /// <summary>Tira espaços a mais, linhas vazias e dias fora das datas da viagem.</summary>
    private static VacationPlanDto Normalise(VacationPlanDto plan, Trip trip) => new()
    {
        RouteMode = plan.RouteMode,
        Bookings = plan.Bookings
            .Select(b => new PlanBookingDto
            {
                Id = b.Id,
                Type = b.Type,
                Name = b.Name.Trim(),
                Date = b.Date,
                Reference = Clean(b.Reference),
                Url = Clean(b.Url),
                Notes = Clean(b.Notes),
                Cost = b.Cost is { } price ? Math.Round(price, 2) : null,
                PaidBy = b.Cost > 0 ? Clean(b.PaidBy) : null,
                SplitBetween = Split(b.Cost, b.PaidBy, b.SplitBetween),
            })
            .ToList(),
        Days = plan.Days
            .Where(d => d.Date >= trip.StartDate && d.Date <= trip.EndDate)
            .Select(d => new PlanDayDto { Date = d.Date, Place = Clean(d.Place), Notes = Clean(d.Notes) })
            .Where(d => d.Place is not null || d.Notes is not null)
            .DistinctBy(d => d.Date)
            .OrderBy(d => d.Date)
            .ToList(),
        Tasks = plan.Tasks
            .Select(t => new PlanTaskDto { Id = t.Id, Text = t.Text.Trim(), Done = t.Done, DueDate = t.DueDate, AssignedTo = Clean(t.AssignedTo) })
            .ToList(),
        Places = plan.Places
            .OrderBy(p => p.IsLodging ? 0 : 1) // o alojamento primeiro, tal como é lido; o resto fica pela ordem em que está
            .Select(p => new PlanPlaceDto
            {
                Id = p.Id,
                Name = p.Name.Trim(),
                // 6 casas decimais ≈ 10 cm: chega
                Latitude = p.Latitude is { } lat ? Math.Round(lat, 6) : null,
                Longitude = p.Longitude is { } lng ? Math.Round(lng, 6) : null,
                // O alojamento tem check-in e check-out (sem check-out = um só dia) e não tem "visitado"
                Date = p.Date,
                EndDate = p.IsLodging && p.Date is not null ? p.EndDate ?? p.Date : null,
                StartTime = p.IsLodging ? null : p.StartTime,
                EndTime = p.IsLodging ? null : p.EndTime,
                Notes = Clean(p.Notes),
                Url = Clean(p.Url),
                Address = p.IsLodging ? Clean(p.Address) : null,
                Reference = p.IsLodging ? Clean(p.Reference) : null,
                Cost = p.IsLodging && p.Cost is { } cost ? Math.Round(cost, 2) : null,
                PaidBy = p.IsLodging && p.Cost > 0 ? Clean(p.PaidBy) : null,
                SplitBetween = p.IsLodging ? Split(p.Cost, p.PaidBy, p.SplitBetween) : [],
                Visited = p.IsVisit && p.Visited, // só os locais a visitar têm "visitado"
                Kind = p.Kind,
            })
            .ToList(),
    };

    /// <summary>Sem custo ou sem quem pagou não há nada para dividir.</summary>
    private static List<string> Split(decimal? cost, string? paidBy, List<string>? people) =>
        cost > 0 && Clean(paidBy) is not null ? (people ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList() : [];

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
