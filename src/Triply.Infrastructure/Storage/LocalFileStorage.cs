using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Triply.Infrastructure.Storage;

/// <summary>Configuração do armazenamento de ficheiros (secção "Storage").</summary>
public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>Pasta dos ficheiros. Um caminho relativo conta a partir da pasta da API.</summary>
    public string LocalPath { get; set; } = "App_Data/uploads";
}

/// <summary>
/// Guarda os ficheiros numa pasta deste servidor. Chega para desenvolvimento e para um só
/// servidor (com um volume do Docker). Com várias instâncias da API é preciso um provider externo.
/// </summary>
public sealed partial class LocalFileStorage(IOptions<StorageOptions> options, IHostEnvironment environment) : IFileStorageService
{
    /// <summary>A API serve os ficheiros aqui (ver FileEndpoints).</summary>
    public const string BaseUrl = "/api/files/";

    private readonly string _root = Path.GetFullPath(Path.Combine(environment.ContentRootPath, options.Value.LocalPath));

    public async Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Primeiro para um ficheiro temporário: nunca fica visível um ficheiro a meio
        var temporary = path + ".tmp";
        try
        {
            await using (var file = File.Create(temporary))
                await content.CopyToAsync(file, ct);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var path = PathOf(key);
        if (File.Exists(path))
            File.Delete(path);
        return Task.CompletedTask;
    }

    public Task<string> GetReadUrlAsync(string key, CancellationToken ct = default) => Task.FromResult(BaseUrl + key);

    /// <summary>O caminho no disco, ou null se a chave não for válida ou o ficheiro não existir.</summary>
    public string? Find(string key) =>
        ValidKey().IsMatch(key) && PathOf(key) is var path && File.Exists(path) ? path : null;

    private string PathOf(string key) =>
        ValidKey().IsMatch(key)
            ? Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar))
            : throw new ArgumentException($"Chave de ficheiro inválida: '{key}'.", nameof(key));

    /// <summary>Só letras, números e hífenes, e um ponto antes da extensão: não dá para sair da pasta com "..".</summary>
    [GeneratedRegex(@"\A[a-z0-9-]+(/[a-z0-9-]+)*\.[a-z0-9]+\z")]
    private static partial Regex ValidKey();
}
