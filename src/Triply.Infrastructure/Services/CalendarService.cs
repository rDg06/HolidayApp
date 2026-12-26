using Triply.Domain.Abstractions;
using Triply.Domain.Entities;
using Triply.Domain.Holidays;
using Triply.Domain.Planning;
using Triply.Infrastructure.Persistence;
using Triply.Application;
using Triply.Domain.Calendar;
using Microsoft.EntityFrameworkCore;

namespace Triply.Infrastructure.Services;

internal sealed class CalendarService(
    TriplyDbContext db,
    ICurrentUser currentUser,
    IHolidayProvider holidayProvider,
    ITripService trips) : ICalendarService
{
    // ---------- Entradas ----------
    //
    // Para quem usa o calendário, uma viagem é uma entrada do tipo "férias". Guardam-se à parte
    // (Trips e Events) e juntam-se aqui.

    public async Task<IReadOnlyList<CalendarEventDto>> GetEventsAsync(int year, CancellationToken ct = default)
    {
        var (yearStart, yearEnd) = YearLimits(year);
        var events = await db.Events.AsNoTracking().Where(e => e.StartDate <= yearEnd && e.EndDate >= yearStart).ToListAsync(ct);
        var trips = await TripsOverlappingYear(year).ToListAsync(ct);

        return events.Select(e => e.ToDto()).Concat(trips.Select(t => t.ToDto())).OrderBy(e => e.StartDate).ToList();
    }

    public async Task<CalendarEventDto?> GetEventAsync(Guid id, CancellationToken ct = default)
    {
        // O calendário é só meu: as viagens dos outros abrem-se em /api/trips
        if (await db.Trips.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct) is { } trip)
            return trip.ToDto();
        return (await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct))?.ToDto();
    }

    public async Task<CalendarEventDto> CreateEventAsync(SaveCalendarEventRequest request, CancellationToken ct = default)
    {
        CalendarEventDto created;
        if (request.Type == EventType.Vacation)
        {
            var trip = new Trip { UserId = currentUser.UserId, Title = "" };
            Apply(trip, request);
            db.Trips.Add(trip);
            created = trip.ToDto();
        }
        else
        {
            var entity = new CalendarEvent { UserId = currentUser.UserId, Title = "" };
            Apply(entity, request);
            db.Events.Add(entity);
            created = entity.ToDto();
        }

        await db.SaveChangesAsync(ct);
        return created;
    }

    public async Task<ServiceResult<CalendarEventDto>> UpdateEventAsync(Guid id, SaveCalendarEventRequest request, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockTripAsync(id, ct); // ninguém guarda o plano enquanto as datas mudam

        var result = await UpdateLockedAsync(id, request, ct);
        if (result.Status == SharingStatus.Ok)
            await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<ServiceResult<CalendarEventDto>> UpdateLockedAsync(Guid id, SaveCalendarEventRequest request, CancellationToken ct)
    {
        if (await db.Trips.FirstOrDefaultAsync(t => t.Id == id, ct) is { } trip)
            return request.Type == EventType.Vacation ? await UpdateTripAsync(trip, request, ct) : await ToEventAsync(trip, request, ct);

        var entity = await db.Events.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (entity is null)
            return ServiceResult<CalendarEventDto>.NotFound;

        if (request.Type == EventType.Vacation)
        {
            // Passa a ser uma viagem, com o mesmo id
            var newTrip = new Trip { Id = id, UserId = entity.UserId, Title = "", CreatedAtUtc = entity.CreatedAtUtc };
            Apply(newTrip, request);
            db.Events.Remove(entity);
            db.Trips.Add(newTrip);
            await db.SaveChangesAsync(ct);
            return ServiceResult<CalendarEventDto>.Ok(newTrip.ToDto());
        }

        Apply(entity, request);
        entity.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return ServiceResult<CalendarEventDto>.Ok(entity.ToDto());
    }

    private async Task<ServiceResult<CalendarEventDto>> UpdateTripAsync(Trip trip, SaveCalendarEventRequest request, CancellationToken ct)
    {
        var datesChanged = trip.StartDate != request.StartDate || trip.EndDate != request.EndDate;
        Apply(trip, request);
        trip.UpdatedAtUtc = DateTime.UtcNow;
        if (datesChanged)
            await TripPlans.FitToDatesAsync(db, trip, ct);

        await db.SaveChangesAsync(ct);
        return ServiceResult<CalendarEventDto>.Ok(trip.ToDto());
    }

    /// <summary>
    /// Umas férias marcadas por engano passam a outro tipo de entrada. Se a viagem já tiver alguma
    /// coisa, recusa: mudar o tipo apagava o plano e as pessoas sem avisar.
    /// </summary>
    private async Task<ServiceResult<CalendarEventDto>> ToEventAsync(Trip trip, SaveCalendarEventRequest request, CancellationToken ct)
    {
        var inUse = trip.IsPublic || trip.Destination is not null || trip.Description is not null || trip.CoverKey is not null
            || await db.VacationPlans.AnyAsync(p => p.TripId == trip.Id, ct)
            || await db.TripExpenses.AnyAsync(e => e.TripId == trip.Id, ct)
            || await db.TripBudgets.AnyAsync(b => b.TripId == trip.Id, ct)
            || await db.TripMembers.AnyAsync(m => m.TripId == trip.Id, ct);
        if (inUse)
            return ServiceResult<CalendarEventDto>.Invalid(
                "Esta viagem já tem um plano, despesas ou pessoas, por isso não pode mudar de tipo. Se não a queres, apaga-a e cria outra entrada.");

        var entity = new CalendarEvent { Id = trip.Id, UserId = trip.UserId, Title = "", CreatedAtUtc = trip.CreatedAtUtc };
        Apply(entity, request);
        db.Trips.Remove(trip);
        db.Events.Add(entity);
        await db.SaveChangesAsync(ct);
        return ServiceResult<CalendarEventDto>.Ok(entity.ToDto());
    }

    public async Task<bool> DeleteEventAsync(Guid id, CancellationToken ct = default)
    {
        if (await trips.DeleteAsync(id, ct))
            return true;
        if (await db.Events.FirstOrDefaultAsync(e => e.Id == id, ct) is not { } entity)
            return false;

        db.Events.Remove(entity);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ---------- Feriados e resumo ----------

    public async Task<IReadOnlyList<HolidayDto>> GetHolidaysAsync(int year, CancellationToken ct = default)
    {
        var settings = await db.GetSettingsOrDefaultAsync(ct);
        return holidayProvider
            .GetHolidays(year, settings.ToHolidayOptions())
            .Select(h => new HolidayDto(h.Date, h.Name, h.Kind))
            .ToList();
    }

    public async Task<YearSummaryDto> GetSummaryAsync(int year, CancellationToken ct = default)
    {
        var settings = await db.GetSettingsOrDefaultAsync(ct);
        var holidays = holidayProvider.GetHolidays(year, settings.ToHolidayOptions());
        var holidayDates = holidays.Select(h => h.Date).ToHashSet();

        var trips = await TripsOverlappingYear(year).ToListAsync(ct);

        // Os dias úteis de férias (as viagens sobrepostas não contam duas vezes)
        var (yearStart, yearEnd) = YearLimits(year);
        var vacationDays = new HashSet<DateOnly>();

        foreach (var trip in trips)
        {
            var from = trip.StartDate < yearStart ? yearStart : trip.StartDate;
            var to = trip.EndDate > yearEnd ? yearEnd : trip.EndDate;

            for (var day = from; day <= to; day = day.AddDays(1))
            {
                if (WorkdayCalculator.IsWorkday(day, holidayDates))
                    vacationDays.Add(day);
            }
        }

        var bridges = BridgeSuggester.Suggest(holidays)
            .Select(b => new BridgeSuggestionDto(
                b.Holiday.Date,
                b.Holiday.Name,
                b.DayOff,
                b.ConsecutiveDaysOff,
                vacationDays.Contains(b.DayOff)))
            .ToList();

        var used = vacationDays.Count;
        return new YearSummaryDto(year, settings.AnnualVacationDays, used, settings.AnnualVacationDays - used, bridges);
    }

    // ---------- Definições ----------

    public async Task<UserSettingsDto> GetSettingsAsync(CancellationToken ct = default) =>
        (await db.GetSettingsOrDefaultAsync(ct)).ToDto();

    public async Task<UserSettingsDto> UpdateSettingsAsync(UserSettingsDto dto, CancellationToken ct = default)
    {
        void Apply(UserSettings settings)
        {
            settings.AnnualVacationDays = dto.AnnualVacationDays;
            settings.IncludeCarnival = dto.IncludeCarnival;
            settings.MunicipalHolidayName = string.IsNullOrWhiteSpace(dto.MunicipalHolidayName) ? null : dto.MunicipalHolidayName.Trim();
            settings.MunicipalHolidayMonth = dto.MunicipalHolidayMonth;
            settings.MunicipalHolidayDay = dto.MunicipalHolidayDay;
        }

        var existing = await db.UserSettings.FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            Apply(existing);
            await db.SaveChangesAsync(ct);
            return existing.ToDto();
        }

        var created = new UserSettings { UserId = currentUser.UserId };
        Apply(created);
        await db.InsertOrUpdateAsync(created, token => db.UserSettings.FirstOrDefaultAsync(token), Apply, ct);
        return (await db.GetSettingsOrDefaultAsync(ct)).ToDto();
    }

    // ---------- Auxiliares ----------

    private static (DateOnly Start, DateOnly End) YearLimits(int year) => (new(year, 1, 1), new(year, 12, 31));

    /// <summary>As minhas viagens com algum dia neste ano.</summary>
    private IQueryable<Trip> TripsOverlappingYear(int year)
    {
        var (yearStart, yearEnd) = YearLimits(year);
        return db.Trips.AsNoTracking().Where(t => t.StartDate <= yearEnd && t.EndDate >= yearStart);
    }

    /// <summary>Só o que o calendário mostra: o destino, a moeda e a descrição ficam como estavam.</summary>
    private static void Apply(Trip trip, SaveCalendarEventRequest request)
    {
        trip.Title = request.Title.Trim();
        trip.StartDate = request.StartDate;
        trip.EndDate = request.EndDate;
        trip.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
    }

    private static void Apply(CalendarEvent entity, SaveCalendarEventRequest request)
    {
        entity.Title = request.Title.Trim();
        entity.StartDate = request.StartDate;
        entity.EndDate = request.EndDate;
        entity.Type = request.Type;
        entity.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
    }
}

internal static class MappingExtensions
{
    public static CalendarEventDto ToDto(this CalendarEvent e) =>
        new(e.Id, e.Title, e.StartDate, e.EndDate, e.Type, e.Notes);

    public static CalendarEventDto ToDto(this Trip t) =>
        new(t.Id, t.Title, t.StartDate, t.EndDate, EventType.Vacation, t.Notes);

    public static UserSettingsDto ToDto(this UserSettings s) => new()
    {
        AnnualVacationDays = s.AnnualVacationDays,
        IncludeCarnival = s.IncludeCarnival,
        MunicipalHolidayName = s.MunicipalHolidayName,
        MunicipalHolidayMonth = s.MunicipalHolidayMonth,
        MunicipalHolidayDay = s.MunicipalHolidayDay,
    };
}
