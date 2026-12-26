namespace Triply.Application.Services;

/// <summary>
/// Publicações com fotografias, e os gostos e comentários delas. Quem não pode ver o perfil do
/// autor recebe a mesma resposta que receberia se a publicação não existisse.
/// </summary>
public interface IPostService
{
    /// <summary>Guarda uma fotografia para uma publicação que ainda não foi feita.</summary>
    Task<PostResult<PhotoDto>> UploadPhotoAsync(byte[] file, CancellationToken ct = default);

    /// <summary>Apaga uma fotografia minha que ainda não foi publicada.</summary>
    Task<bool> DeleteDraftAsync(Guid photoId, CancellationToken ct = default);

    /// <summary>Se posso ver este ficheiro (a chave no armazenamento).</summary>
    Task<bool> CanReadFileAsync(string key, CancellationToken ct = default);

    Task<PostResult<PostDto>> CreateAsync(CreatePostRequest request, CancellationToken ct = default);
    Task<PostDto?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Apaga uma publicação minha e os ficheiros dela.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken ct = default);

    Task<LikesDto?> SetLikeAsync(Guid id, bool like, CancellationToken ct = default);

    /// <summary>Todos os comentários, do mais antigo para o mais recente.</summary>
    Task<IReadOnlyList<CommentDto>?> GetCommentsAsync(Guid id, CancellationToken ct = default);
    Task<CommentResult> AddCommentAsync(Guid id, string? text, CancellationToken ct = default);
    Task<CommentResult> DeleteCommentAsync(Guid id, Guid commentId, CancellationToken ct = default);
}

/// <summary>O que ficou feito, ou a mensagem a mostrar.</summary>
public sealed record PostResult<T>(SharingStatus Status, T? Value = null, string? Error = null) where T : class
{
    public static PostResult<T> Ok(T value) => new(SharingStatus.Ok, value);
    public static PostResult<T> Invalid(string error) => new(SharingStatus.Invalid, Error: error);
    public static PostResult<T> Forbidden(string error) => new(SharingStatus.Forbidden, Error: error);
}
