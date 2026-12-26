using Triply.Api.Identity;
using Triply.Application.Validation;

namespace Triply.Api.Endpoints;

/// <summary>Publicações com fotografias, e os gostos e comentários delas.</summary>
public static class PostEndpoints
{
    public static RouteGroupBuilder MapPostEndpoints(this RouteGroupBuilder api)
    {
        var posts = api.MapGroup("/posts").WithTags("Publicações");

        // POST /api/posts/photos — envia uma fotografia (o ficheiro no corpo do pedido) para uma publicação por fazer
        posts.MapPost("/photos", async (HttpRequest request, IPostService service, CancellationToken ct) =>
            !IsBinary(request) ? Results.StatusCode(StatusCodes.Status415UnsupportedMediaType)
            : await UploadBody.ReadAsync(request, PostRules.MaxPhotoBytes, ct) is { } file
                ? (await service.UploadPhotoAsync(file, ct)).ToHttp("Photo")
                : Results.Problem(title: PostRules.PhotoTooLarge, statusCode: StatusCodes.Status413PayloadTooLarge))
            .RequireRateLimiting(AuthenticationSetup.UploadPolicy);

        // DELETE /api/posts/photos/{id} — desiste de uma fotografia ainda não publicada
        posts.MapDelete("/photos/{id:guid}", async (Guid id, IPostService service, CancellationToken ct) =>
            await service.DeleteDraftAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        // POST /api/posts — publica as fotografias enviadas, pela ordem indicada
        posts.MapPost("/", async (CreatePostRequest request, IPostService service, CancellationToken ct) =>
            (await service.CreateAsync(request, ct)).ToHttp("Post"));

        posts.MapGet("/{id:guid}", async (Guid id, IPostService service, CancellationToken ct) =>
            await service.GetAsync(id, ct) is { } post ? Results.Ok(post) : Results.NotFound());
        posts.MapDelete("/{id:guid}", async (Guid id, IPostService service, CancellationToken ct) =>
            await service.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        // Guardar, gostos e comentários: as mesmas rotas das viagens (ver FeedEndpoints)
        posts.MapPut("/{id:guid}/save", async (Guid id, IPostService service, CancellationToken ct) =>
            await service.SetSavedAsync(id, true, ct) ? Results.NoContent() : Results.NotFound());
        posts.MapDelete("/{id:guid}/save", async (Guid id, IPostService service, CancellationToken ct) =>
            await service.SetSavedAsync(id, false, ct) ? Results.NoContent() : Results.NotFound());
        posts.MapPut("/{id:guid}/like", async (Guid id, IPostService service, CancellationToken ct) =>
            await service.SetLikeAsync(id, true, ct) is { } likes ? Results.Ok(likes) : Results.NotFound());
        posts.MapDelete("/{id:guid}/like", async (Guid id, IPostService service, CancellationToken ct) =>
            await service.SetLikeAsync(id, false, ct) is { } likes ? Results.Ok(likes) : Results.NotFound());
        posts.MapGet("/{id:guid}/comments", async (Guid id, IPostService service, CancellationToken ct) =>
            await service.GetCommentsAsync(id, ct) is { } comments ? Results.Ok(comments) : Results.NotFound());
        posts.MapPost("/{id:guid}/comments", async (Guid id, AddCommentRequest request, IPostService service, CancellationToken ct) =>
            FeedEndpoints.ToResult(await service.AddCommentAsync(id, request.Text, ct)));
        posts.MapDelete("/{id:guid}/comments/{commentId:guid}", async (Guid id, Guid commentId, IPostService service, CancellationToken ct) =>
            FeedEndpoints.ToResult(await service.DeleteCommentAsync(id, commentId, ct)));

        return api;
    }

    private static bool IsBinary(HttpRequest request) =>
        request.ContentType?.StartsWith("application/octet-stream", StringComparison.OrdinalIgnoreCase) == true;
}
