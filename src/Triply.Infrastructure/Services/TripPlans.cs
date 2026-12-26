using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Triply.Application;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;

namespace Triply.Infrastructure.Services;

/// <summary>
/// Lê e guarda os planos das viagens. Os dias e as atividades estão em tabelas (TripDays e
/// TripActivities). As reservas, o alojamento, as tarefas e as despesas ainda estão no JSON de
/// <see cref="VacationPlan"/>. O resto da aplicação só vê o <see cref="VacationPlanDto"/> completo.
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

        return saved.ToDictionary(p => p.TripId, p =>
        {
            var plan = Deserialize(p.Content);
            plan.Days = days[p.TripId].Select(d => new PlanDayDto { Date = d.Date, Place = d.Place, Notes = d.Notes }).ToList();
            plan.Places = [.. plan.Places.Where(x => x.IsLodging), .. activities[p.TripId].Select(ToDto)];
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
            Expenses = plan.Expenses,
            Places = plan.Places.Where(p => p.IsLodging).ToList(),
        });

        var days = await db.TripDays.Where(d => d.TripId == trip.Id).ToDictionaryAsync(d => d.Date, ct);
        foreach (var item in plan.Days)
        {
            if (!days.Remove(item.Date, out var day))
                db.TripDays.Add(day = new TripDay { TripId = trip.Id, Date = item.Date });
            (day.Place, day.Notes) = (item.Place, item.Notes);
        }
        db.TripDays.RemoveRange(days.Values); // os que ficaram vazios

        // Cada atividade mantém o id enquanto existir. Um id que não é desta viagem conta como nova.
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

        var content = FitContent(entity.Content, start, end);
        if (content is not null)
            entity.Content = content;
        if (content is not null || days.Count > 0 || activities.Count > 0)
            entity.UpdatedAtUtc = DateTime.UtcNow; // versão nova: quem tiver o plano aberto recarrega-o
    }

    /// <summary>As reservas e os alojamentos do JSON. Devolve o conteúdo novo, ou null se nada mudou.</summary>
    private static string? FitContent(string content, DateOnly start, DateOnly end)
    {
        var plan = Deserialize(content);
        var changed = false;

        foreach (var booking in plan.Bookings.Where(b => b.Date < start || b.Date > end))
        {
            booking.Date = null;
            changed = true;
        }

        foreach (var lodging in plan.Places.Where(p => p.Date is not null))
        {
            var from = lodging.Date!.Value;
            var to = lodging.EndDate ?? from;
            if (to < start || from > end)
            {
                (lodging.Date, lodging.EndDate) = (null, null);
                changed = true;
                continue;
            }

            if (from < start)
            {
                lodging.Date = start;
                changed = true;
            }
            if (lodging.EndDate > end)
            {
                lodging.EndDate = end;
                changed = true;
            }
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
