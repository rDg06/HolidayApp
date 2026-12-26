using Triply.Domain.Entities;
using Triply.Application;
using Triply.Application.Validation;

namespace Triply.Application.Services;

/// <summary>
/// The feed (public trips of everyone, newest first) and the likes and comments on trips.
/// Likes and comments work on any trip I can see: public ones, and private ones I was added to.
/// </summary>
public interface IFeedService
{
    /// <summary>A page of the feed: skips the first <paramref name="skip"/> trips.</summary>
    /// <param name="username">Só as viagens públicas desta pessoa. Null: as de toda a gente.</param>
    /// <param name="following">Só de quem eu sigo.</param>
    Task<FeedPageDto> GetFeedAsync(int skip, string? username = null, bool following = false, CancellationToken ct = default);

    /// <summary>
    /// O que guardei e ainda posso ver, do guardado mais recentemente para o mais antigo.
    /// </summary>
    Task<FeedPageDto> GetSavedAsync(int skip, CancellationToken ct = default);

    /// <summary>Guarda a viagem, ou deixa de a guardar. False se não a puder ver.</summary>
    Task<bool> SetSavedAsync(Guid eventId, bool saved, CancellationToken ct = default);

    /// <summary>Likes or unlikes the trip. Null if I cannot see it.</summary>
    Task<LikesDto?> SetLikeAsync(Guid eventId, bool like, CancellationToken ct = default);

    /// <summary>All the comments, oldest first. Null if I cannot see the trip.</summary>
    Task<IReadOnlyList<CommentDto>?> GetCommentsAsync(Guid eventId, CancellationToken ct = default);

    Task<CommentResult> AddCommentAsync(Guid eventId, string? text, CancellationToken ct = default);

    /// <summary>Whoever wrote it, or the trip's owner, can delete it.</summary>
    Task<CommentResult> DeleteCommentAsync(Guid eventId, Guid commentId, CancellationToken ct = default);
}

/// <summary>Result of writing or deleting a comment (message ready to show when it was not done).</summary>
public sealed record CommentResult(SharingStatus Status, CommentDto? Comment = null, string? Error = null)
{
    public static CommentResult NotFound { get; } = new(SharingStatus.NotFound);
}
