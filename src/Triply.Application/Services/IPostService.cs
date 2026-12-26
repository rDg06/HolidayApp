namespace Triply.Application.Services;

/// <summary>
/// Publicações com fotografias, e os gostos e comentários delas. Quem não pode ver o perfil do
/// autor recebe a mesma resposta que receberia se a publicação não existisse.
/// </summary>
public interface IPostService
{
    /// <summary>Guarda uma fotografia para uma publicação que ainda não foi feita.</summary>
    Task<ServiceResult<PhotoDto>> UploadPhotoAsync(byte[] file, CancellationToken ct = default);

    /// <summary>Apaga uma fotografia minha que ainda não foi publicada.</summary>
    Task<bool> DeleteDraftAsync(Guid photoId, CancellationToken ct = default);

    /// <summary>Se posso ver este ficheiro (a chave no armazenamento).</summary>
    Task<bool> CanReadFileAsync(string key, CancellationToken ct = default);

    Task<ServiceResult<PostDto>> CreateAsync(CreatePostRequest request, CancellationToken ct = default);
    Task<PostDto?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Apaga uma publicação minha e os ficheiros dela.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>Guarda a publicação, ou deixa de a guardar. False se não a puder ver.</summary>
    Task<bool> SetSavedAsync(Guid id, bool saved, CancellationToken ct = default);

    Task<LikesDto?> SetLikeAsync(Guid id, bool like, CancellationToken ct = default);

    /// <summary>Todos os comentários, do mais antigo para o mais recente.</summary>
    Task<IReadOnlyList<CommentDto>?> GetCommentsAsync(Guid id, CancellationToken ct = default);
    Task<CommentResult> AddCommentAsync(Guid id, string? text, CancellationToken ct = default);
    Task<CommentResult> DeleteCommentAsync(Guid id, Guid commentId, CancellationToken ct = default);
}
