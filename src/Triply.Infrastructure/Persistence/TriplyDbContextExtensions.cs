using Triply.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Triply.Infrastructure.Persistence;

internal static class TriplyDbContextExtensions
{
    /// <summary>
    /// Returns the saved settings or the defaults (without saving,
    /// to avoid conflicts when several requests arrive in parallel).
    /// </summary>
    public static async Task<UserSettings> GetSettingsOrDefaultAsync(this TriplyDbContext db, CancellationToken ct) =>
        await db.UserSettings.AsNoTracking().FirstOrDefaultAsync(ct)
        ?? new UserSettings { UserId = db.CurrentUserId };

    /// <summary>
    /// Saves a new row; if another request created it in the meantime (e.g. a double click on
    /// "Save"), applies the changes to that row instead of failing.
    /// </summary>
    public static async Task InsertOrUpdateAsync<TEntity>(
        this TriplyDbContext db,
        TEntity entity,
        Func<CancellationToken, Task<TEntity?>> findExisting,
        Action<TEntity> applyChanges,
        CancellationToken ct)
        where TEntity : class
    {
        db.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.Entry(entity).State = EntityState.Detached;

            var existing = await findExisting(ct);
            if (existing is null)
                throw; // not a race: the error is something else

            applyChanges(existing);
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// Bloqueia a viagem até ao fim da transação: quem quiser guardar o plano ou mudar as datas dela ao
    /// mesmo tempo espera, e depois já vê a versão nova.
    /// </summary>
    public static Task LockTripAsync(this TriplyDbContext db, Guid tripId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "Trips" WHERE "Id" = {tripId} FOR UPDATE""", ct);
}
