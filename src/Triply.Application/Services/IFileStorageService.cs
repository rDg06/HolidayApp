namespace Triply.Application.Services;

/// <summary>
/// Onde ficam os ficheiros enviados (fotografias). A base de dados só guarda a chave de cada
/// ficheiro, nunca os bytes.
/// </summary>
/// <remarks>
/// A interface não assume disco nem URLs públicos, para servir também o Cloudflare R2, o Azure
/// Blob Storage ou o S3: aí, <see cref="GetReadUrlAsync"/> devolve um URL assinado.
/// As chaves são sempre geradas pelo servidor (ex.: "avatars/{guid}.webp"), nunca pelo utilizador.
/// </remarks>
public interface IFileStorageService
{
    Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct = default);

    /// <summary>Apaga o ficheiro. Se já não existir, não faz nada.</summary>
    Task DeleteAsync(string key, CancellationToken ct = default);

    /// <summary>O endereço de onde o browser pode ler o ficheiro.</summary>
    Task<string> GetReadUrlAsync(string key, CancellationToken ct = default);
}
