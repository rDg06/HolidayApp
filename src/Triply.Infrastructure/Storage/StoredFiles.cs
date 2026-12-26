using Microsoft.Extensions.Logging;

namespace Triply.Infrastructure.Storage;

/// <summary>Apagar ficheiros que já não são de ninguém.</summary>
internal static class StoredFiles
{
    /// <summary>
    /// Apaga-os depois de a base de dados já não os referir. Se falhar, fica um ficheiro a mais no
    /// armazenamento, mas ninguém o consegue abrir: basta registar.
    /// </summary>
    public static async Task DeleteAsync(IFileStorageService storage, ILogger logger, IEnumerable<string?> keys)
    {
        foreach (var key in keys.OfType<string>())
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
}
