using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Triply.Application;
using Triply.Application.Services;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;
using Triply.Infrastructure.Storage;

namespace Triply.Infrastructure.Services;

internal sealed class TripService(TriplyDbContext db, TripAccess access, IFileStorageService storage, ILogger<TripService> logger) : ITripService
{
    public async Task<TripDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(id, ct);
        return trip is null ? null : await ToDtoAsync(trip, role, ct);
    }

    public async Task<TripDto> CreateAsync(SaveTripRequest request, CancellationToken ct = default)
    {
        var trip = new Trip { UserId = access.Me, Title = "" };
        Apply(trip, request);
        db.Trips.Add(trip);
        await db.SaveChangesAsync(ct);
        return await ToDtoAsync(trip, TripRole.Owner, ct);
    }

    public async Task<ServiceResult<TripDto>> UpdateAsync(Guid id, SaveTripRequest request, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockTripAsync(id, ct); // ninguém guarda o plano enquanto as datas mudam

        var (found, role) = await access.FindAsync(id, ct);
        if (found is null)
            return ServiceResult<TripDto>.NotFound;
        if (role is not (TripRole.Owner or TripRole.Editor))
            return ServiceResult<TripDto>.Forbidden(CannotEdit);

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

        var currency = trip.Currency;
        Apply(trip, request);

        // Os pagamentos entre pessoas não têm moeda própria: noutra moeda, as contas deixavam de bater certo
        if (trip.Currency != currency && await db.TripPayments.AnyAsync(p => p.TripId == id, ct))
            return ServiceResult<TripDto>.Invalid("Não podes mudar a moeda de uma viagem com pagamentos entre pessoas. Apaga-os primeiro, no orçamento.");

        // As despesas ficam na moeda em que foram pagas. As taxas eram para a moeda antiga da viagem.
        if (trip.Currency != currency)
            await db.TripExpenses.Where(e => e.TripId == id).ExecuteUpdateAsync(s => s.SetProperty(e => e.Rate, (decimal?)null), ct);

        trip.UpdatedAtUtc = DateTime.UtcNow;
        if (datesChanged)
            await TripPlans.FitToDatesAsync(db, trip, ct);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<TripDto>.Ok(await ToDtoAsync(trip, role, ct));
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        // O filtro global só encontra as minhas
        var trip = await db.Trips.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (trip is null)
            return false;

        db.Trips.Remove(trip);
        await db.SaveChangesAsync(ct);
        await StoredFiles.DeleteAsync(storage, logger, [trip.CoverKey, trip.CoverThumbnailKey]);
        return true;
    }

    // ---------- Fotografia de capa ----------

    public async Task<ServiceResult<TripDto>> SetCoverAsync(Guid id, byte[] file, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(id, ct);
        if (trip is null)
            return ServiceResult<TripDto>.NotFound;
        if (role is not (TripRole.Owner or TripRole.Editor))
            return ServiceResult<TripDto>.Forbidden(CannotEdit);
        if (trip.IsPublic && !await access.CanPublishAsync(ct))
            return ServiceResult<TripDto>.Forbidden(TripAccess.ConfirmEmailFirst);

        var (photo, error) = await PhotoImage.CreateAsync(file, ct);
        if (photo is null)
            return ServiceResult<TripDto>.Invalid(error!);

        // Nomes novos a cada fotografia: o browser nunca mostra a antiga por a ter guardada
        var name = Guid.NewGuid().ToString("N");
        var large = $"trips/{name}.{UploadedImage.Extension}";
        var small = $"trips/{name}-s.{UploadedImage.Extension}";

        var replaced = false;
        try
        {
            await storage.UploadAsync(large, new MemoryStream(photo.Large), UploadedImage.ContentType, ct);
            await storage.UploadAsync(small, new MemoryStream(photo.Thumbnail), UploadedImage.ContentType, ct);
            replaced = await ReplaceCoverAsync(trip, large, small, ct);
        }
        finally
        {
            if (!replaced)
                await StoredFiles.DeleteAsync(storage, logger, [large, small]);
        }

        if (!replaced)
            return ServiceResult<TripDto>.Conflict(CoverConflict);

        (trip.CoverKey, trip.CoverThumbnailKey) = (large, small);
        return ServiceResult<TripDto>.Ok(await ToDtoAsync(trip, role, ct));
    }

    public async Task<ServiceResult<TripDto>> RemoveCoverAsync(Guid id, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(id, ct);
        if (trip is null)
            return ServiceResult<TripDto>.NotFound;
        if (role is not (TripRole.Owner or TripRole.Editor))
            return ServiceResult<TripDto>.Forbidden(CannotEdit);

        if (trip.CoverKey is not null && !await ReplaceCoverAsync(trip, null, null, ct))
            return ServiceResult<TripDto>.Conflict(CoverConflict);

        (trip.CoverKey, trip.CoverThumbnailKey) = (null, null);
        return ServiceResult<TripDto>.Ok(await ToDtoAsync(trip, role, ct));
    }

    public async Task<ServiceResult<TripDto>> SetLandscapeAsync(Guid id, Landscape? landscape, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(id, ct);
        if (trip is null)
            return ServiceResult<TripDto>.NotFound;
        if (role is not (TripRole.Owner or TripRole.Editor))
            return ServiceResult<TripDto>.Forbidden(CannotEdit);

        // Tal como a capa, não muda a versão: os detalhes que alguém tenha abertos continuam certos
        await db.Trips.IgnoreQueryFilters().Where(t => t.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Landscape, landscape), ct);
        trip.Landscape = landscape;
        return ServiceResult<TripDto>.Ok(await ToDtoAsync(trip, role, ct));
    }

    public Task<bool> CanReadCoverAsync(string key, CancellationToken ct = default) =>
        access.VisibleTrips().AnyAsync(t => t.CoverKey == key || t.CoverThumbnailKey == key, ct);

    /// <summary>
    /// Troca a capa e apaga os ficheiros da anterior. A condição sobre a capa anterior vai no próprio
    /// UPDATE: com duas trocas ao mesmo tempo só uma ganha, e não ficam ficheiros esquecidos. Não muda
    /// a versão da viagem, porque os detalhes que alguém tenha abertos continuam certos.
    /// </summary>
    private async Task<bool> ReplaceCoverAsync(Trip trip, string? large, string? small, CancellationToken ct)
    {
        var previous = trip.CoverKey;
        var updated = await db.Trips.IgnoreQueryFilters()
            .Where(t => t.Id == trip.Id && t.CoverKey == previous)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.CoverKey, large).SetProperty(t => t.CoverThumbnailKey, small), ct);
        if (updated == 0)
            return false;

        await StoredFiles.DeleteAsync(storage, logger, [trip.CoverKey, trip.CoverThumbnailKey]);
        return true;
    }

    private const string CoverConflict = "Outra pessoa mudou a capa ao mesmo tempo. Recarrega a página e tenta outra vez.";
    private const string CannotEdit = "Só podes ver esta viagem. Pede a quem a criou que te deixe editar.";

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

    private async Task<TripDto> ToDtoAsync(Trip t, TripRole role, CancellationToken ct) => new(
        t.Id, t.Title, t.StartDate, t.EndDate, t.Destination, t.CountryCode, t.Currency, t.Description,
        role == TripRole.PublicViewer ? null : t.Notes, // as notas são de quem participa
        role, VacationPlanService.VersionOf(t.UpdatedAtUtc), await access.CoverAsync(t, ct), t.Landscape);
}
