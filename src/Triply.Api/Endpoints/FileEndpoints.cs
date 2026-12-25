using Triply.Infrastructure.Storage;

namespace Triply.Api.Endpoints;

/// <summary>Serve os ficheiros do armazenamento local. Só para quem tem sessão iniciada.</summary>
public static class FileEndpoints
{
    public static RouteGroupBuilder MapFileEndpoints(this RouteGroupBuilder api)
    {
        // GET /api/files/avatars/{name} — só a pasta dos avatares, que qualquer conta pode ver.
        // Conteúdo privado (ex.: fotografias de viagens privadas) vai precisar de outra verificação.
        api.MapGet("/files/avatars/{name}", (string name, LocalFileStorage storage, HttpContext context) =>
        {
            if (storage.Find($"avatars/{name}") is not { } path)
                return Results.NotFound();

            // Cada fotografia nova tem outro nome, por isso o browser pode guardá-la para sempre
            context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(path, AvatarImage.ContentType);
        })
        .WithTags("Ficheiros");

        return api;
    }
}
