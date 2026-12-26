using Microsoft.EntityFrameworkCore;
using Triply.Application;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;

namespace Triply.Infrastructure.Services;

/// <summary>
/// Lê e guarda os planos das viagens. Os dias, as atividades, o alojamento, as outras reservas e as
/// tarefas têm cada um a sua tabela; <see cref="VacationPlan"/> tem o que é do plano inteiro. As despesas são à parte (<see cref="TripExpenseService"/>). O resto da
/// aplicação só vê o <see cref="VacationPlanDto"/> completo.
/// Aqui não se verifica quem pode ver a viagem: quem chama já passou pelo <see cref="TripAccess"/>.
/// </summary>
internal static class TripPlans
{
    /// <summary>Os planos destas viagens, por id. As que ainda não têm plano ficam de fora.</summary>
    public static async Task<Dictionary<Guid, VacationPlanDto>> LoadAsync(TriplyDbContext db, IReadOnlyCollection<Guid> tripIds, CancellationToken ct)
    {
        var saved = await db.VacationPlans.IgnoreQueryFilters().AsNoTracking().Where(p => tripIds.Contains(p.TripId)).ToListAsync(ct);
        if (saved.Count == 0)
            return [];

        var days = (await db.TripDays.AsNoTracking().Where(d => tripIds.Contains(d.TripId)).OrderBy(d => d.Date).ToListAsync(ct)).ToLookup(d => d.TripId);
        var activities = (await db.TripActivities.AsNoTracking().Where(a => tripIds.Contains(a.TripId)).OrderBy(a => a.SortOrder).ToListAsync(ct)).ToLookup(a => a.TripId);
        var lodgings = (await db.TripAccommodations.AsNoTracking().Where(a => tripIds.Contains(a.TripId)).OrderBy(a => a.SortOrder).ToListAsync(ct)).ToLookup(a => a.TripId);

        var bookings = (await db.TripBookings.AsNoTracking().Where(b => tripIds.Contains(b.TripId)).OrderBy(b => b.SortOrder).ToListAsync(ct)).ToLookup(b => b.TripId);
        var tasks = (await db.TripTasks.AsNoTracking().Where(t => tripIds.Contains(t.TripId)).OrderBy(t => t.SortOrder).ToListAsync(ct)).ToLookup(t => t.TripId);
        var usernames = await TripPeople.UsernamesAsync(db,
            [
                .. TripPeople.In(lodgings.SelectMany(l => l)),
                .. TripPeople.In(bookings.SelectMany(b => b)),
                .. tasks.SelectMany(t => t).Where(t => t.AssignedToId is not null).Select(t => t.AssignedToId!.Value),
            ], ct);

        return saved.ToDictionary(p => p.TripId, p =>
        {
            var plan = new VacationPlanDto { RouteMode = p.RouteMode };
            plan.Days = days[p.TripId].Select(d => new PlanDayDto { Date = d.Date, Place = d.Place, Notes = d.Notes }).ToList();
            plan.Tasks = tasks[p.TripId].Select(t => ToDto(t, usernames)).ToList();
            plan.Bookings = bookings[p.TripId].Select(b => ToDto(b, usernames)).ToList();
            plan.Places = [.. lodgings[p.TripId].Select(l => ToDto(l, usernames)), .. activities[p.TripId].Select(ToDto)];
            plan.Version = VacationPlanService.VersionOf(p.UpdatedAtUtc);
            return plan;
        });
    }

    /// <summary>
    /// Troca o plano guardado por este, que já vem validado e limpo. Não chama SaveChanges. Quem chama
    /// tem a viagem bloqueada (<see cref="TriplyDbContextExtensions.LockTripAsync"/>).
    /// </summary>
    /// <param name="people">Os ids por nome de utilizador (<see cref="TripPeople.KnownAsync"/>), já com toda a gente que o plano refere.</param>
    public static async Task StoreAsync(TriplyDbContext db, Trip trip, VacationPlanDto plan, IReadOnlyDictionary<string, Guid> people, DateTime savedAtUtc, CancellationToken ct)
    {
        var entity = await db.VacationPlans.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.TripId == trip.Id, ct);
        if (entity is null)
        {
            // O plano é do dono da viagem, mesmo que outra pessoa o guarde primeiro
            entity = new VacationPlan { TripId = trip.Id, UserId = trip.UserId };
            db.VacationPlans.Add(entity);
        }
        entity.UpdatedAtUtc = savedAtUtc;
        entity.RouteMode = plan.RouteMode;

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
            (lodging.PaidById, lodging.SplitBetween) = Ids(item.PaidBy, item.SplitBetween, people);
        }
        db.TripAccommodations.RemoveRange(lodgings.Values);

        var bookings = await db.TripBookings.Where(b => b.TripId == trip.Id).ToDictionaryAsync(b => b.Id, ct);
        var line = 0;
        foreach (var item in plan.Bookings)
        {
            if (item.Id is not { } id || !bookings.Remove(id, out var booking))
                db.TripBookings.Add(booking = new TripBooking { TripId = trip.Id, Name = "" });
            item.Id = booking.Id;

            booking.SortOrder = line++;
            (booking.Type, booking.Name, booking.Date) = (item.Type, item.Name, item.Date);
            (booking.Price, booking.Reference) = (item.Cost, item.Reference);
            (booking.Notes, booking.Url) = (item.Notes, item.Url);
            (booking.PaidById, booking.SplitBetween) = Ids(item.PaidBy, item.SplitBetween, people);
        }
        db.TripBookings.RemoveRange(bookings.Values);

        var tasks = await db.TripTasks.Where(t => t.TripId == trip.Id).ToDictionaryAsync(t => t.Id, ct);
        var number = 0;
        foreach (var item in plan.Tasks)
        {
            if (item.Id is not { } id || !tasks.Remove(id, out var task))
                db.TripTasks.Add(task = new TripTask { TripId = trip.Id, Text = "" });
            item.Id = task.Id;

            task.SortOrder = number++;
            (task.Text, task.Done, task.DueDate) = (item.Text, item.Done, item.DueDate);
            task.AssignedToId = item.AssignedTo is null ? null : people[item.AssignedTo];
        }
        db.TripTasks.RemoveRange(tasks.Values);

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

        var bookings = await db.TripBookings.Where(b => b.TripId == trip.Id && (b.Date < start || b.Date > end)).ToListAsync(ct);
        foreach (var booking in bookings)
            booking.Date = null;

        if (bookings.Count > 0 || days.Count > 0 || activities.Count > 0 || lodgings.Count > 0)
            entity.UpdatedAtUtc = DateTime.UtcNow; // versão nova: quem tiver o plano aberto recarrega-o
    }

    private static (Guid?, List<Guid>) Ids(string? paidBy, List<string> splitBetween, IReadOnlyDictionary<string, Guid> people) =>
        (paidBy is null ? null : people[paidBy], splitBetween.Select(name => people[name]).ToList());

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

    private static PlanPlaceDto ToDto(TripAccommodation a, Dictionary<Guid, string> usernames) => new()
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
        PaidBy = a.PaidById is { } payer ? usernames[payer] : null,
        SplitBetween = a.SplitBetween.Select(id => usernames[id]).ToList(),
    };

    private static PlanTaskDto ToDto(TripTask t, Dictionary<Guid, string> usernames) => new()
    {
        Id = t.Id,
        Text = t.Text,
        Done = t.Done,
        DueDate = t.DueDate,
        AssignedTo = t.AssignedToId is { } id ? usernames[id] : null,
    };

    private static PlanBookingDto ToDto(TripBooking b, Dictionary<Guid, string> usernames) => new()
    {
        Id = b.Id,
        Type = b.Type,
        Name = b.Name,
        Date = b.Date,
        Cost = b.Price,
        Reference = b.Reference,
        Url = b.Url,
        Notes = b.Notes,
        PaidBy = b.PaidById is { } payer ? usernames[payer] : null,
        SplitBetween = b.SplitBetween.Select(id => usernames[id]).ToList(),
    };
}
