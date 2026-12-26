using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Triply.Application.Validation;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;
using Triply.Infrastructure.Storage;

namespace Triply.Infrastructure.Services;

internal sealed class PostService(TriplyDbContext db, TripAccess access, IFileStorageService storage, ILogger<PostService> logger) : IPostService
{
    /// <summary>Fotografias por publicar que cada conta pode ter. Acima disto, as mais antigas são apagadas.</summary>
    private const int MaxDrafts = 2 * PostRules.MaxPhotos;

    // ---------- Fotografias ----------

    public async Task<ServiceResult<PhotoDto>> UploadPhotoAsync(byte[] file, CancellationToken ct = default)
    {
        if (!await access.CanPublishAsync(ct))
            return ServiceResult<PhotoDto>.Forbidden(TripAccess.ConfirmEmailFirst);

        var (photo, error) = await PhotoImage.CreateAsync(file, ct);
        if (photo is null)
            return ServiceResult<PhotoDto>.Invalid(error!);

        var name = Guid.NewGuid().ToString("N");
        var media = new PostMedia
        {
            UserId = access.Me,
            StorageKey = $"posts/{name}.{UploadedImage.Extension}",
            ThumbnailKey = $"posts/{name}-s.{UploadedImage.Extension}",
            Width = photo.Width,
            Height = photo.Height,
        };

        // Primeiro a linha: se falhar a meio, a limpeza dos rascunhos sabe que ficheiros apagar
        db.PostMedia.Add(media);
        await db.SaveChangesAsync(ct);
        await storage.UploadAsync(media.StorageKey, new MemoryStream(photo.Large), UploadedImage.ContentType, ct);
        await storage.UploadAsync(media.ThumbnailKey, new MemoryStream(photo.Thumbnail), UploadedImage.ContentType, ct);

        var excess = await db.PostMedia.AsNoTracking()
            .Where(m => m.UserId == access.Me && m.PostId == null)
            .OrderByDescending(m => m.CreatedAtUtc).ThenByDescending(m => m.Id)
            .Skip(MaxDrafts)
            .ToListAsync(ct);
        foreach (var old in excess)
            await DraftPhotos.DeleteAsync(db, storage, logger, old, ct);

        return ServiceResult<PhotoDto>.Ok(await ToPhotoAsync(media, ct));
    }

    public async Task<bool> DeleteDraftAsync(Guid photoId, CancellationToken ct = default) =>
        await db.PostMedia.AsNoTracking().FirstOrDefaultAsync(m => m.Id == photoId && m.UserId == access.Me && m.PostId == null, ct) is { } draft
        && await DraftPhotos.DeleteAsync(db, storage, logger, draft, ct);

    public Task<bool> CanReadFileAsync(string key, CancellationToken ct = default)
    {
        var me = access.Me;
        var visible = access.VisiblePosts().Select(p => p.Id);
        return db.PostMedia.AnyAsync(m => (m.StorageKey == key || m.ThumbnailKey == key)
            && (m.UserId == me || (m.PostId != null && visible.Contains(m.PostId.Value))), ct);
    }

    // ---------- Publicações ----------

    public async Task<ServiceResult<PostDto>> CreateAsync(CreatePostRequest request, CancellationToken ct = default)
    {
        if (PostRules.Validate(request) is { } error)
            return ServiceResult<PostDto>.Invalid(error);
        if (!await access.CanPublishAsync(ct))
            return ServiceResult<PostDto>.Forbidden(TripAccess.ConfirmEmailFirst);

        if (request.TripId is { } tripId
            && (await access.FindAsync(tripId, ct)).Role is not (TripRole.Owner or TripRole.Editor or TripRole.Viewer))
            return ServiceResult<PostDto>.Invalid("Só podes associar viagens em que participas.");

        var ids = request.PhotoIds.ToList();
        var photos = await db.PostMedia.Where(m => ids.Contains(m.Id) && m.UserId == access.Me && m.PostId == null).ToListAsync(ct);
        if (photos.Count != ids.Count)
            return ServiceResult<PostDto>.Invalid(PhotosGone);

        var post = new Post
        {
            UserId = access.Me,
            Caption = string.IsNullOrWhiteSpace(request.Caption) ? null : request.Caption.Trim(),
            EventId = request.TripId,
        };
        db.Posts.Add(post);
        foreach (var photo in photos)
        {
            photo.PostId = post.Id;
            photo.SortOrder = ids.IndexOf(photo.Id);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Dois toques em "Publicar": o segundo já não encontra as fotografias livres
            return ServiceResult<PostDto>.Invalid(PhotosGone);
        }

        return ServiceResult<PostDto>.Ok((await GetAsync(post.Id, ct))!);
    }

    private const string PhotosGone = "Algumas fotografias já não estão disponíveis. Escolhe-as outra vez.";

    public async Task<PostDto?> GetAsync(Guid id, CancellationToken ct = default) =>
        (await LoadAsync([id], ct)).GetValueOrDefault(id);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var photos = await db.PostMedia.AsNoTracking().Where(m => m.PostId == id).ToListAsync(ct);

        // As foreign keys apagam as linhas das fotografias, dos gostos e dos comentários
        if (await db.Posts.Where(p => p.Id == id && p.UserId == access.Me).ExecuteDeleteAsync(ct) == 0)
            return false;

        await DraftPhotos.DeleteFilesAsync(storage, logger, photos);
        return true;
    }

    /// <summary>As publicações que posso ver, por id, com os gostos e os comentários mais recentes.</summary>
    public async Task<Dictionary<Guid, PostDto>> LoadAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
            return [];

        var me = access.Me;
        var posts = await access.VisiblePosts().AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        var photos = (await db.PostMedia.AsNoTracking()
            .Where(m => m.PostId != null && ids.Contains(m.PostId.Value))
            .OrderBy(m => m.SortOrder)
            .ToListAsync(ct)).ToLookup(m => m.PostId!.Value);

        var likes = await db.PostLikes.AsNoTracking()
            .Where(l => ids.Contains(l.PostId))
            .GroupBy(l => l.PostId)
            .Select(g => new { g.Key, Count = g.Count(), Mine = g.Any(l => l.UserId == me) })
            .ToDictionaryAsync(x => x.Key, ct);
        var commentCounts = await db.PostComments.AsNoTracking()
            .Where(c => ids.Contains(c.PostId))
            .GroupBy(c => c.PostId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var latest = new Dictionary<Guid, List<PostComment>>();
        foreach (var id in commentCounts.Keys)
        {
            var newest = await db.PostComments.AsNoTracking()
                .Where(c => c.PostId == id)
                .OrderByDescending(c => c.CreatedAtUtc)
                .Take(FeedService.LatestComments)
                .ToListAsync(ct);
            newest.Reverse(); // do mais antigo para o mais recente, como uma conversa
            latest[id] = newest;
        }

        // O nome de uma viagem privada não aparece a quem não a pode ver
        var tripIds = posts.Where(p => p.EventId is not null).Select(p => p.EventId!.Value).Distinct().ToList();
        var trips = tripIds.Count == 0
            ? []
            : await access.VisibleTrips().Where(e => tripIds.Contains(e.Id))
                .Select(e => new PostTripDto(e.Id, e.Title, e.UserId == me))
                .ToDictionaryAsync(t => t.Id, ct);

        var people = await access.PeopleAsync(
            posts.Select(p => p.UserId).Concat(latest.Values.SelectMany(list => list).Select(c => c.UserId)), ct);

        var saved = (await db.SavedPosts.Where(s => s.UserId == me && ids.Contains(s.PostId)).Select(s => s.PostId).ToListAsync(ct)).ToHashSet();

        var result = new Dictionary<Guid, PostDto>();
        foreach (var post in posts)
        {
            var urls = new List<PhotoDto>();
            foreach (var photo in photos[post.Id])
                urls.Add(await ToPhotoAsync(photo, ct));

            var like = likes.GetValueOrDefault(post.Id);
            result[post.Id] = new PostDto(
                post.Id,
                people.GetValueOrDefault(post.UserId) ?? TripAccess.Unknown,
                post.UserId == me,
                post.Caption,
                urls,
                post.EventId is { } tripId ? trips.GetValueOrDefault(tripId) : null,
                DateTime.SpecifyKind(post.CreatedAtUtc, DateTimeKind.Utc),
                like?.Count ?? 0,
                like?.Mine ?? false,
                commentCounts.GetValueOrDefault(post.Id),
                latest.GetValueOrDefault(post.Id)?.Select(c => ToDto(c, post.UserId, people)).ToList() ?? [],
                saved.Contains(post.Id));
        }
        return result;
    }

    // ---------- Guardar, gostos e comentários ----------

    public async Task<bool> SetSavedAsync(Guid id, bool saved, CancellationToken ct = default)
    {
        if (await FindAsync(id, ct) is null)
            return false;

        var me = access.Me;
        if (!saved)
        {
            await db.SavedPosts.Where(s => s.PostId == id && s.UserId == me).ExecuteDeleteAsync(ct);
        }
        else if (!await db.SavedPosts.AnyAsync(s => s.PostId == id && s.UserId == me, ct))
        {
            db.SavedPosts.Add(new SavedPost { PostId = id, UserId = me });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear(); // dois toques ao mesmo tempo: a chave só deixa ficar um
            }
        }
        return true;
    }

    public async Task<LikesDto?> SetLikeAsync(Guid id, bool like, CancellationToken ct = default)
    {
        if (await FindAsync(id, ct) is null)
            return null;

        var me = access.Me;
        if (!like)
        {
            await db.PostLikes.Where(l => l.PostId == id && l.UserId == me).ExecuteDeleteAsync(ct);
        }
        else if (!await db.PostLikes.AnyAsync(l => l.PostId == id && l.UserId == me, ct))
        {
            db.PostLikes.Add(new PostLike { PostId = id, UserId = me });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear(); // dois toques ao mesmo tempo: a chave só deixa ficar um
            }
        }

        return new LikesDto(await db.PostLikes.CountAsync(l => l.PostId == id, ct), like);
    }

    public async Task<IReadOnlyList<CommentDto>?> GetCommentsAsync(Guid id, CancellationToken ct = default)
    {
        if (await FindAsync(id, ct) is not { } post)
            return null;

        var comments = await db.PostComments.AsNoTracking().Where(c => c.PostId == id).OrderBy(c => c.CreatedAtUtc).ToListAsync(ct);
        var people = await access.PeopleAsync(comments.Select(c => c.UserId), ct);
        return comments.Select(c => ToDto(c, post.UserId, people)).ToList();
    }

    public async Task<CommentResult> AddCommentAsync(Guid id, string? text, CancellationToken ct = default)
    {
        if (await FindAsync(id, ct) is not { } post)
            return CommentResult.NotFound;
        if (CommentValidator.Validate(text) is { } error)
            return new CommentResult(SharingStatus.Invalid, Error: error);
        if (!await access.CanPublishAsync(ct))
            return new CommentResult(SharingStatus.Forbidden, Error: TripAccess.ConfirmEmailFirst);

        var comment = new PostComment { PostId = id, UserId = access.Me, Text = text!.Trim() };
        db.PostComments.Add(comment);
        await db.SaveChangesAsync(ct);
        return new CommentResult(SharingStatus.Ok, ToDto(comment, post.UserId, await access.PeopleAsync([comment.UserId], ct)));
    }

    public async Task<CommentResult> DeleteCommentAsync(Guid id, Guid commentId, CancellationToken ct = default)
    {
        if (await FindAsync(id, ct) is not { } post
            || await db.PostComments.FirstOrDefaultAsync(c => c.Id == commentId && c.PostId == id, ct) is not { } comment)
            return CommentResult.NotFound;
        if (comment.UserId != access.Me && post.UserId != access.Me)
            return new CommentResult(SharingStatus.Forbidden, Error: "Só quem escreveu o comentário, ou o autor da publicação, o pode apagar.");

        db.PostComments.Remove(comment);
        await db.SaveChangesAsync(ct);
        return new CommentResult(SharingStatus.Ok);
    }

    // ---------- Auxiliares ----------

    private Task<Post?> FindAsync(Guid id, CancellationToken ct) =>
        access.VisiblePosts().AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);

    private async Task<PhotoDto> ToPhotoAsync(PostMedia media, CancellationToken ct) => new(
        media.Id,
        await storage.GetReadUrlAsync(media.StorageKey, ct),
        await storage.GetReadUrlAsync(media.ThumbnailKey, ct),
        media.Width,
        media.Height);

    private CommentDto ToDto(PostComment comment, Guid authorId, Dictionary<Guid, PersonDto> people) => new(
        comment.Id,
        people.GetValueOrDefault(comment.UserId) ?? TripAccess.Unknown,
        comment.Text,
        DateTime.SpecifyKind(comment.CreatedAtUtc, DateTimeKind.Utc),
        comment.UserId == access.Me || authorId == access.Me);
}
