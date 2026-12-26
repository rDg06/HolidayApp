using Microsoft.EntityFrameworkCore;
using Triply.Application;
using Triply.Application.Services;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;

namespace Triply.Infrastructure.Services;

internal sealed class TripService(TriplyDbContext db, TripAccess access) : ITripService
{
    public async Task<TripDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(id, ct);
        return trip is null ? null : ToDto(trip, role);
    }

    public async Task<TripDto> CreateAsync(SaveTripRequest request, CancellationToken ct = default)
    {
        var trip = new Trip { UserId = access.Me, Title = "" };
        Apply(trip, request);
        db.Trips.Add(trip);
        await db.SaveChangesAsync(ct);
        return ToDto(trip, TripRole.Owner);
    }

    public async Task<ServiceResult<TripDto>> UpdateAsync(Guid id, SaveTripRequest request, CancellationToken ct = default)
    {
        var (found, role) = await access.FindAsync(id, ct);
        if (found is null)
            return ServiceResult<TripDto>.NotFound;
        if (role is not (TripRole.Owner or TripRole.Editor))
            return ServiceResult<TripDto>.Forbidden("Só podes ver esta viagem. Pede a quem a criou que te deixe editar.");

        var trip = await db.Trips.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == id, ct);
        if (trip is null)
            return ServiceResult<TripDto>.NotFound; // apagada entretanto

        // Outra pessoa guardou depois de eu abrir: não lhe apagar as alterações
        if (request.Version is { } version && version != VacationPlanService.VersionOf(trip.UpdatedAtUtc))
            return ServiceResult<TripDto>.Conflict("Outra pessoa mudou os dados desta viagem depois de a abrires. "
                + "Recarrega a página para veres a versão nova e faz as tuas alterações outra vez.");

        var datesChanged = trip.StartDate != request.StartDate || trip.EndDate != request.EndDate;
        if (role != TripRole.Owner && (datesChanged || trip.Title != request.Title.Trim()))
            return ServiceResult<TripDto>.Forbidden("Só quem criou a viagem pode mudar o título e as datas.");

        Apply(trip, request);
        trip.UpdatedAtUtc = DateTime.UtcNow;
        if (datesChanged)
            await VacationPlanService.FitPlanAsync(db, trip, ct);

        await db.SaveChangesAsync(ct);
        return ServiceResult<TripDto>.Ok(ToDto(trip, role));
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        // O filtro global só encontra as minhas
        var trip = await db.Trips.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (trip is null)
            return false;

        db.Trips.Remove(trip);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static void Apply(Trip trip, SaveTripRequest request)
    {
        trip.Title = request.Title.Trim();
        trip.StartDate = request.StartDate;
        trip.EndDate = request.EndDate;
        trip.Destination = Clean(request.Destination);
        trip.CountryCode = Clean(request.CountryCode);
        trip.Currency = Clean(request.Currency) ?? Trip.DefaultCurrency;
        trip.Description = Clean(request.Description);
        trip.Notes = Clean(request.Notes);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static TripDto ToDto(Trip t, TripRole role) => new(
        t.Id, t.Title, t.StartDate, t.EndDate, t.Destination, t.CountryCode, t.Currency, t.Description,
        role == TripRole.PublicViewer ? null : t.Notes, // as notas são de quem participa
        role, VacationPlanService.VersionOf(t.UpdatedAtUtc));
}
