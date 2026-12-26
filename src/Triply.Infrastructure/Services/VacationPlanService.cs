using System.Text.Json;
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
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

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
        var plans = await db.VacationPlans.IgnoreQueryFilters().AsNoTracking()
            .Where(p => ids.Contains(p.TripId))
            .ToDictionaryAsync(p => p.TripId, p => Deserialize(p.Content), ct);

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
            var bookingsTotal = plan.Bookings.Sum(b => b.Cost ?? 0);

            return new VacationSummaryDto(
                e.Id,
                e.Title,
                e.StartDate,
                e.EndDate,
                WorkdayCalculator.CountWorkdays(e.StartDate, e.EndDate, holidayDates),
                e.Destination,
                plan.Bookings.Count,
                plan.Places.Count(p => p.IsVisit),
                plan.Places.Count(p => p.IsVisit && p.Visited),
                plan.Tasks.Count,
                plan.Tasks.Count(t => t.Done),
                plan.Expenses.Sum(x => x.Planned ?? 0) + bookingsTotal,
                plan.Expenses.Sum(x => x.Actual ?? 0) + bookingsTotal,
                MapPoints(plan, e.Destination ?? e.Title),
                e.UserId == me ? TripRole.Owner : added[e.Id] ? TripRole.Editor : TripRole.Viewer,
                e.UserId == me ? null : owners.GetValueOrDefault(e.UserId) ?? TripAccess.Unknown,
                peopleCount.GetValueOrDefault(e.Id),
                e.IsPublic,
                e.Currency,
                covers[e.Id]);
        }).ToList();
    }

    /// <summary>
    /// Os pontos da viagem no mapa "Onde já estive": cada alojamento (uma viagem por várias cidades
    /// tem vários) ou, sem alojamento, o centro dos locais marcados. Sem locais fica vazio e o
    /// browser procura o destino pelo nome.
    /// </summary>
    private static List<MapPointDto> MapPoints(VacationPlanDto plan, string name)
    {
        static bool HasCoordinates(PlanPlaceDto p) => p.Latitude != 0 || p.Longitude != 0;

        var lodgings = plan.Places
            .Where(p => p.IsLodging && HasCoordinates(p))
            .OrderBy(p => p.Date ?? DateOnly.MaxValue)
            .Select(p => new MapPointDto(p.Name, p.Latitude, p.Longitude))
            .DistinctBy(p => (Math.Round(p.Latitude, 3), Math.Round(p.Longitude, 3)))
            .ToList();
        if (lodgings.Count > 0)
            return lodgings;

        var places = plan.Places.Where(HasCoordinates).ToList();
        return places.Count == 0
            ? []
            : [new MapPointDto(name, places.Average(p => p.Latitude), places.Average(p => p.Longitude))];
    }

    public async Task<VacationPlanDto?> GetPlanAsync(Guid tripId, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(tripId, ct);
        if (trip is null)
            return null;

        var entity = await db.VacationPlans.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(p => p.TripId == tripId, ct);
        var plan = entity is null ? new VacationPlanDto() : Deserialize(entity.Content);

        // Com a referência de uma reserva (voo, hotel) dá para a mudar ou cancelar: quem só vê a
        // viagem por ser pública não a recebe.
        if (role == TripRole.PublicViewer)
        {
            foreach (var booking in plan.Bookings)
                booking.Reference = null;
        }

        // As datas da viagem podem ter mudado: os dias que ficaram de fora já não aparecem
        plan.Days = plan.Days.Where(d => d.Date >= trip.StartDate && d.Date <= trip.EndDate).ToList();
        plan.Version = VersionOf(entity);
        return plan;
    }

    public async Task<SavePlanResult> SavePlanAsync(Guid tripId, VacationPlanDto plan, CancellationToken ct = default)
    {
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

        var existing = await db.VacationPlans.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.TripId == tripId, ct);

        // Outra pessoa guardou depois de este plano ser aberto: não lhe apagar as alterações
        if (plan.Version is { } version && version != VersionOf(existing))
            return SavePlanResult.Outdated;

        var clean = Normalise(plan, trip);
        var content = JsonSerializer.Serialize(clean, Json); // a versão não vai no conteúdo (é a hora em que foi guardado)
        var savedAt = DateTime.UtcNow;

        void Apply(VacationPlan entity)
        {
            entity.Content = content;
            entity.UpdatedAtUtc = savedAt;
        }

        if (existing is not null)
        {
            Apply(existing);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            await db.InsertOrUpdateAsync(
                // O plano é do dono da viagem, mesmo que outra pessoa o guarde primeiro
                new VacationPlan { TripId = tripId, UserId = trip.UserId, Content = content, UpdatedAtUtc = savedAt },
                token => db.VacationPlans.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.TripId == tripId, token),
                Apply,
                ct);
        }

        clean.Version = VersionOf(savedAt);
        return SavePlanResult.Saved(clean);
    }

    /// <summary>As datas da viagem mudaram: ajusta o plano dela, se houver. Não chama SaveChanges.</summary>
    internal static async Task FitPlanAsync(TriplyDbContext db, Trip trip, CancellationToken ct)
    {
        if (await db.VacationPlans.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.TripId == trip.Id, ct) is { } plan
            && FitToDates(plan.Content, trip.StartDate, trip.EndDate) is { } fitted)
        {
            plan.Content = fitted;
            plan.UpdatedAtUtc = DateTime.UtcNow; // versão nova: quem tiver o plano aberto recarrega-o
        }
    }

    /// <summary>
    /// As datas da viagem mudaram: ajusta o plano, para se poder continuar a guardar (senão, as
    /// reservas e os locais fora das datas impediam-no até serem corrigidos à mão). Só se perdem as
    /// notas dos dias que saíram da viagem:
    /// <list type="bullet">
    /// <item>As reservas e os locais com data fora da viagem ficam sem dia.</item>
    /// <item>Um alojamento que ainda apanhe a viagem é cortado às datas dela.</item>
    /// </list>
    /// Devolve o conteúdo novo, ou null se nada mudou.
    /// </summary>
    internal static string? FitToDates(string content, DateOnly start, DateOnly end)
    {
        var plan = Deserialize(content);
        var changed = false;
        bool Outside(DateOnly date) => date < start || date > end;

        foreach (var booking in plan.Bookings.Where(b => b.Date is { } d && Outside(d)))
        {
            booking.Date = null;
            changed = true;
        }

        foreach (var place in plan.Places.Where(p => p.Date is not null))
        {
            var from = place.Date!.Value;
            var to = place.EndDate ?? from;
            if (to < start || from > end)
            {
                place.Date = null;
                place.EndDate = null;
                changed = true;
                continue;
            }

            if (from < start)
            {
                place.Date = start;
                changed = true;
            }
            if (place.EndDate is { } checkOut && checkOut > end)
            {
                place.EndDate = end;
                changed = true;
            }
        }

        var days = plan.Days.Where(d => !Outside(d.Date)).ToList();
        if (days.Count != plan.Days.Count)
        {
            plan.Days = days;
            changed = true;
        }

        return changed ? JsonSerializer.Serialize(plan, Json) : null;
    }

    /// <summary>A versão de um plano: a hora em que foi guardado (0 se ainda não existir).</summary>
    private static long VersionOf(VacationPlan? entity) => entity is null ? 0 : VersionOf(entity.UpdatedAtUtc);

    /// <summary>
    /// Milissegundos desde 1970 (0 se nunca foi guardado). Cabem num número do JavaScript sem
    /// arredondar, ao contrário dos "ticks" do .NET.
    /// </summary>
    internal static long VersionOf(DateTime? savedAtUtc) =>
        savedAtUtc is { } at ? (at.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond : 0;

    internal static VacationPlanDto Deserialize(string content)
    {
        try
        {
            return JsonSerializer.Deserialize<VacationPlanDto>(content, Json) ?? new VacationPlanDto();
        }
        catch (JsonException)
        {
            // Conteúdo estragado não pode impedir a página de abrir
            return new VacationPlanDto();
        }
    }

    /// <summary>Tira espaços a mais, linhas vazias e dias fora das datas da viagem.</summary>
    private static VacationPlanDto Normalise(VacationPlanDto plan, Trip trip) => new()
    {
        RouteMode = plan.RouteMode,
        Bookings = plan.Bookings
            .Select(b => new PlanBookingDto
            {
                Type = b.Type,
                Name = b.Name.Trim(),
                Date = b.Date,
                Reference = Clean(b.Reference),
                Url = Clean(b.Url),
                Notes = Clean(b.Notes),
                Cost = b.Cost,
            })
            .ToList(),
        Days = plan.Days
            .Where(d => d.Date >= trip.StartDate && d.Date <= trip.EndDate)
            .Select(d => new PlanDayDto { Date = d.Date, Place = Clean(d.Place), Activities = Clean(d.Activities) })
            .Where(d => d.Place is not null || d.Activities is not null)
            .DistinctBy(d => d.Date)
            .OrderBy(d => d.Date)
            .ToList(),
        Tasks = plan.Tasks
            .Select(t => new PlanTaskDto { Text = t.Text.Trim(), Done = t.Done })
            .ToList(),
        Expenses = plan.Expenses
            .Select(e => new PlanExpenseDto
            {
                Category = e.Category,
                Description = Clean(e.Description),
                Planned = e.Planned,
                Actual = e.Actual,
            })
            .ToList(),
        Places = plan.Places
            .Select(p => new PlanPlaceDto
            {
                Name = p.Name.Trim(),
                // 6 casas decimais ≈ 10 cm: chega
                Latitude = Math.Round(p.Latitude, 6),
                Longitude = Math.Round(p.Longitude, 6),
                // O alojamento tem check-in e check-out (sem check-out = um só dia) e não tem "visitado"
                Date = p.Date,
                EndDate = p.IsLodging && p.Date is not null ? p.EndDate ?? p.Date : null,
                Notes = Clean(p.Notes),
                Url = Clean(p.Url),
                Visited = p.IsVisit && p.Visited, // só os locais a visitar têm "visitado"
                Kind = p.Kind,
            })
            .ToList(),
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
