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
                ? ToResult(await service.UploadPhotoAsync(file, ct), "Photo")
                : Results.Problem(title: PostRules.PhotoTooLarge, statusCode: StatusCodes.Status413PayloadTooLarge))
            .RequireRateLimiting(AuthenticationSetup.UploadPolicy);

        // DELETE /api/posts/photos/{id} — desiste de uma fotografia ainda não publicada
        posts.MapDelete("/photos/{id:guid}", async (Guid id, IPostService service, CancellationToken ct) =>
            await service.DeleteDraftAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        // POST /api/posts — publica as fotografias enviadas, pela ordem indicada
        posts.MapPost("/", async (CreatePostRequest request, IPostService service, CancellationToken ct) =>
            ToResult(await service.CreateAsync(request, ct), "Post"));

        posts.MapGet("/{id:guid}", async (Guid id, IPostService service, CancellationToken ct) =>
            await service.GetAsync(id, ct) is { } post ? Results.Ok(post) : Results.NotFound());
        posts.MapDelete("/{id:guid}", async (Guid id, IPostService service, CancellationToken ct) =>
            await service.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        // Gostos e comentários: as mesmas rotas das viagens (ver FeedEndpoints)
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

    private static IResult ToResult<T>(PostResult<T> result, string field) where T : class => result.Status switch
    {
        SharingStatus.Ok => Results.Ok(result.Value),
        SharingStatus.Forbidden => Results.Problem(title: result.Error, statusCode: StatusCodes.Status403Forbidden),
        SharingStatus.Invalid => Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [result.Error ?? "Pedido inválido."] }),
        _ => Results.NotFound(),
    };
}
