using Triply.Infrastructure.Storage;

namespace Triply.Api.Endpoints;

/// <summary>Serve os ficheiros do armazenamento local. Só para quem tem sessão iniciada.</summary>
public static class FileEndpoints
{
    public static RouteGroupBuilder MapFileEndpoints(this RouteGroupBuilder api)
    {
        // Cada pasta tem a sua regra de acesso: uma pasta nova precisa de um endpoint novo aqui.

        // GET /api/files/avatars/{name} — qualquer conta pode ver os avatares
        api.MapGet("/files/avatars/{name}", (string name, LocalFileStorage storage, HttpContext context) =>
        {
            // Cada fotografia nova tem outro nome, por isso o browser pode guardá-la para sempre
            return Send(storage, $"avatars/{name}", context, "private, max-age=31536000, immutable");
        })
        .WithTags("Ficheiros");

        // GET /api/files/posts/{name} — só quem pode ver a publicação (ou o autor, antes de publicar)
        api.MapGet("/files/posts/{name}", async (string name, LocalFileStorage storage, IPostService posts, HttpContext context, CancellationToken ct) =>
            await posts.CanReadFileAsync($"posts/{name}", ct)
                ? Send(storage, $"posts/{name}", context, "private, max-age=86400") // o acesso pode mudar: só um dia
                : Results.NotFound())
        .WithTags("Ficheiros");

        // GET /api/files/trips/{name} — as capas: só quem pode ver a viagem
        api.MapGet("/files/trips/{name}", async (string name, LocalFileStorage storage, ITripService trips, HttpContext context, CancellationToken ct) =>
            await trips.CanReadCoverAsync($"trips/{name}", ct)
                ? Send(storage, $"trips/{name}", context, "private, max-age=86400") // o acesso pode mudar: só um dia
                : Results.NotFound())
        .WithTags("Ficheiros");

        return api;
    }

    private static IResult Send(LocalFileStorage storage, string key, HttpContext context, string cacheControl)
    {
        if (storage.Find(key) is not { } path)
            return Results.NotFound();

        context.Response.Headers.CacheControl = cacheControl;
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(path, UploadedImage.ContentType);
    }
}
