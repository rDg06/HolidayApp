using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;

namespace Triply.Infrastructure.Services;

/// <summary>Apagar fotografias: as linhas da base de dados e os ficheiros.</summary>
internal static class DraftPhotos
{
    /// <summary>
    /// Apaga um rascunho. Devolve false se entretanto foi publicado: a condição vai no próprio
    /// DELETE, por isso nunca se apagam os ficheiros de uma publicação.
    /// </summary>
    public static async Task<bool> DeleteAsync(TriplyDbContext db, IFileStorageService storage, ILogger logger, PostMedia draft, CancellationToken ct)
    {
        if (await db.PostMedia.Where(m => m.Id == draft.Id && m.PostId == null).ExecuteDeleteAsync(ct) == 0)
            return false;
        await DeleteFilesAsync(storage, logger, [draft]);
        return true;
    }

    /// <summary>Se falhar, fica um ficheiro a mais no armazenamento, mas ninguém o consegue abrir: basta registar.</summary>
    public static async Task DeleteFilesAsync(IFileStorageService storage, ILogger logger, IEnumerable<PostMedia> photos)
    {
        foreach (var key in photos.SelectMany(p => new[] { p.StorageKey, p.ThumbnailKey }))
        {
            try
            {
                await storage.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Não foi possível apagar o ficheiro {Key}.", key);
            }
        }
    }

    /// <summary>Apaga as fotografias enviadas antes de <paramref name="before"/> que nunca foram publicadas.</summary>
    public static async Task DeleteOldAsync(TriplyDbContext db, IFileStorageService storage, ILogger logger, DateTime before, CancellationToken ct)
    {
        var old = await db.PostMedia.AsNoTracking().Where(m => m.PostId == null && m.CreatedAtUtc < before).ToListAsync(ct);
        foreach (var draft in old)
            await DeleteAsync(db, storage, logger, draft, ct);
    }
}

/// <summary>De hora a hora, apaga as fotografias escolhidas há mais de um dia e nunca publicadas.</summary>
internal sealed class DraftPhotoCleaner(IServiceScopeFactory scopes, TimeProvider time, ILogger<DraftPhotoCleaner> logger) : BackgroundService
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), time);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await DraftPhotos.DeleteOldAsync(
                    scope.ServiceProvider.GetRequiredService<TriplyDbContext>(),
                    scope.ServiceProvider.GetRequiredService<IFileStorageService>(),
                    logger, time.GetUtcNow().UtcDateTime - KeepFor, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Não foi possível apagar as fotografias por publicar. Nova tentativa daqui a uma hora.");
            }
            catch (Exception)
            {
                return; // a API está a parar
            }
        }
        while (await NextAsync(timer, stoppingToken));
    }

    private static async Task<bool> NextAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
