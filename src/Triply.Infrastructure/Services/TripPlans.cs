using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Triply.Application;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;

namespace Triply.Infrastructure.Services;

/// <summary>
/// Lê e guarda os planos das viagens. Os dias, as atividades e o alojamento estão em
/// tabelas (TripDays, TripActivities e TripAccommodations). As outras reservas e as tarefas
/// ainda estão no JSON de <see cref="VacationPlan"/>. As despesas são à parte (<see cref="TripExpenseService"/>). O resto da aplicação só vê o <see cref="VacationPlanDto"/> completo.
/// Aqui não se verifica quem pode ver a viagem: quem chama já passou pelo <see cref="TripAccess"/>.
/// </summary>
internal static class TripPlans
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Os planos destas viagens, por id. As que ainda não têm plano ficam de fora.</summary>
    public static async Task<Dictionary<Guid, VacationPlanDto>> LoadAsync(TriplyDbContext db, IReadOnlyCollection<Guid> tripIds, CancellationToken ct)
    {
        var saved = await db.VacationPlans.IgnoreQueryFilters().AsNoTracking().Where(p => tripIds.Contains(p.TripId)).ToListAsync(ct);
        if (saved.Count == 0)
            return [];

        var days = (await db.TripDays.AsNoTracking().Where(d => tripIds.Contains(d.TripId)).OrderBy(d => d.Date).ToListAsync(ct)).ToLookup(d => d.TripId);
        var activities = (await db.TripActivities.AsNoTracking().Where(a => tripIds.Contains(a.TripId)).OrderBy(a => a.SortOrder).ToListAsync(ct)).ToLookup(a => a.TripId);
        var lodgings = (await db.TripAccommodations.AsNoTracking().Where(a => tripIds.Contains(a.TripId)).OrderBy(a => a.SortOrder).ToListAsync(ct)).ToLookup(a => a.TripId);

        return saved.ToDictionary(p => p.TripId, p =>
        {
            var plan = Deserialize(p.Content);
            plan.Days = days[p.TripId].Select(d => new PlanDayDto { Date = d.Date, Place = d.Place, Notes = d.Notes }).ToList();
            plan.Places = [.. lodgings[p.TripId].Select(ToDto), .. activities[p.TripId].Select(ToDto)];
            plan.Version = VacationPlanService.VersionOf(p.UpdatedAtUtc);
            return plan;
        });
    }

    /// <summary>
    /// Troca o plano guardado por este, que já vem validado e limpo. Não chama SaveChanges. Quem chama
    /// tem a viagem bloqueada (<see cref="TriplyDbContextExtensions.LockTripAsync"/>).
    /// </summary>
    public static async Task StoreAsync(TriplyDbContext db, Trip trip, VacationPlanDto plan, DateTime savedAtUtc, CancellationToken ct)
    {
        var entity = await db.VacationPlans.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.TripId == trip.Id, ct);
        if (entity is null)
        {
            // O plano é do dono da viagem, mesmo que outra pessoa o guarde primeiro
            entity = new VacationPlan { TripId = trip.Id, UserId = trip.UserId, Content = "" };
            db.VacationPlans.Add(entity);
        }
        entity.UpdatedAtUtc = savedAtUtc;
        entity.Content = Serialize(new VacationPlanDto
        {
            RouteMode = plan.RouteMode,
            Bookings = plan.Bookings,
            Tasks = plan.Tasks,
        });

        var days = await db.TripDays.Where(d => d.TripId == trip.Id).ToDictionaryAsync(d => d.Date, ct);
        foreach (var item in plan.Days)
        {
            if (!days.Remove(item.Date, out var day))
                db.TripDays.Add(day = new TripDay { TripId = trip.Id, Date = item.Date });
            (day.Place, day.Notes) = (item.Place, item.Notes);
        }
        db.TripDays.RemoveRange(days.Values); // os que ficaram vazios

        // Cada alojamento e cada atividade mantêm o id enquanto existirem. Um id que não é desta viagem
        // (ou que é do outro tipo) conta como novo.
        var lodgings = await db.TripAccommodations.Where(a => a.TripId == trip.Id).ToDictionaryAsync(a => a.Id, ct);
        var position = 0;
        foreach (var item in plan.Lodgings)
        {
            if (item.Id is not { } id || !lodgings.Remove(id, out var lodging))
                db.TripAccommodations.Add(lodging = new TripAccommodation { TripId = trip.Id, Name = "" });
            item.Id = lodging.Id;

            lodging.SortOrder = position++;
            (lodging.Name, lodging.Address) = (item.Name, item.Address);
            (lodging.CheckIn, lodging.CheckOut) = (item.Date, item.EndDate);
            (lodging.Price, lodging.Reference) = (item.Cost, item.Reference);
            (lodging.Latitude, lodging.Longitude) = (item.Latitude, item.Longitude);
            (lodging.Notes, lodging.Url) = (item.Notes, item.Url);
        }
        db.TripAccommodations.RemoveRange(lodgings.Values);

        var activities = await db.TripActivities.Where(a => a.TripId == trip.Id).ToDictionaryAsync(a => a.Id, ct);
        var order = 0;
        foreach (var item in plan.Places.Where(p => !p.IsLodging))
        {
            if (item.Id is not { } id || !activities.Remove(id, out var activity))
                db.TripActivities.Add(activity = new TripActivity { TripId = trip.Id, Title = "" });
            item.Id = activity.Id;

            activity.SortOrder = order++;
            activity.Title = item.Name;
            activity.Kind = item.Kind;
            activity.Date = item.Date;
            (activity.StartTime, activity.EndTime) = (item.StartTime, item.EndTime);
            (activity.Latitude, activity.Longitude) = (item.Latitude, item.Longitude);
            (activity.Notes, activity.Url) = (item.Notes, item.Url);
            activity.Visited = item.Visited;
        }
        db.TripActivities.RemoveRange(activities.Values);
    }

    /// <summary>
    /// As datas da viagem mudaram: ajusta o plano, para se poder continuar a guardar (senão, as
    /// reservas e as atividades fora das datas impediam-no até serem corrigidas à mão). Só se perdem as
    /// notas dos dias que saíram da viagem:
    /// <list type="bullet">
    /// <item>As reservas e as atividades com data fora da viagem ficam sem dia.</item>
    /// <item>Um alojamento que ainda apanhe a viagem é cortado às datas dela.</item>
    /// </list>
    /// Não chama SaveChanges. Quem chama tem a viagem bloqueada.
    /// </summary>
    public static async Task FitToDatesAsync(TriplyDbContext db, Trip trip, CancellationToken ct)
    {
        if (await db.VacationPlans.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.TripId == trip.Id, ct) is not { } entity)
            return;

        var (start, end) = (trip.StartDate, trip.EndDate);
        var days = await db.TripDays.Where(d => d.TripId == trip.Id && (d.Date < start || d.Date > end)).ToListAsync(ct);
        db.TripDays.RemoveRange(days);

        var activities = await db.TripActivities.Where(a => a.TripId == trip.Id && (a.Date < start || a.Date > end)).ToListAsync(ct);
        foreach (var activity in activities)
            activity.Date = null;

        var lodgings = await db.TripAccommodations.Where(a => a.TripId == trip.Id && (a.CheckIn < start || a.CheckOut > end)).ToListAsync(ct);
        foreach (var lodging in lodgings)
        {
            if (lodging.CheckOut < start || lodging.CheckIn > end)
                (lodging.CheckIn, lodging.CheckOut) = (null, null);
            else
                (lodging.CheckIn, lodging.CheckOut) = (lodging.CheckIn < start ? start : lodging.CheckIn, lodging.CheckOut > end ? end : lodging.CheckOut);
        }

        var content = FitContent(entity.Content, start, end);
        if (content is not null)
            entity.Content = content;
        if (content is not null || days.Count > 0 || activities.Count > 0 || lodgings.Count > 0)
            entity.UpdatedAtUtc = DateTime.UtcNow; // versão nova: quem tiver o plano aberto recarrega-o
    }

    /// <summary>As reservas do JSON. Devolve o conteúdo novo, ou null se nada mudou.</summary>
    private static string? FitContent(string content, DateOnly start, DateOnly end)
    {
        var plan = Deserialize(content);
        var changed = false;

        foreach (var booking in plan.Bookings.Where(b => b.Date < start || b.Date > end))
        {
            booking.Date = null;
            changed = true;
        }

        return changed ? Serialize(plan) : null;
    }

    private static PlanPlaceDto ToDto(TripActivity a) => new()
    {
        Id = a.Id,
        Name = a.Title,
        Kind = a.Kind,
        Date = a.Date,
        StartTime = a.StartTime,
        EndTime = a.EndTime,
        Latitude = a.Latitude,
        Longitude = a.Longitude,
        Notes = a.Notes,
        Url = a.Url,
        Visited = a.Visited,
    };

    private static PlanPlaceDto ToDto(TripAccommodation a) => new()
    {
        Id = a.Id,
        Kind = PlaceKind.Lodging,
        Name = a.Name,
        Address = a.Address,
        Date = a.CheckIn,
        EndDate = a.CheckOut,
        Cost = a.Price,
        Reference = a.Reference,
        Latitude = a.Latitude,
        Longitude = a.Longitude,
        Notes = a.Notes,
        Url = a.Url,
    };

    private static string Serialize(VacationPlanDto plan) => JsonSerializer.Serialize(plan, Json);

    private static VacationPlanDto Deserialize(string content)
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
}
