using Triply.Application.Services;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;
using Triply.Application;
using Triply.Application.Validation;
using Microsoft.EntityFrameworkCore;

namespace Triply.Infrastructure.Services;

internal sealed class FeedService(TriplyDbContext db, TripAccess access, PostService posts) : IFeedService
{
    public const int PageSize = 10;

    /// <summary>Comentários mais recentes que aparecem em cada entrada do feed (os outros abrem a pedido).</summary>
    public const int LatestComments = 2;

    /// <summary>Places sent for each trip's map (enough to see the trip; keeps the feed light).</summary>
    private const int MapPlaces = 60;

    public async Task<FeedPageDto> GetFeedAsync(int skip, string? username = null, bool following = false, CancellationToken ct = default)
    {
        var visiblePeople = access.VisiblePeople();
        var publicTrips = db.Trips.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.IsPublic && visiblePeople.Contains(e.UserId));
        var visiblePosts = access.VisiblePosts();
        if (username is not null)
        {
            var name = AccountValidator.NormaliseUsername(username).ToUpperInvariant();
            publicTrips = publicTrips.Where(e => db.Users.Any(u => u.Id == e.UserId && u.NormalizedUserName == name));
            visiblePosts = visiblePosts.Where(p => db.Users.Any(u => u.Id == p.UserId && u.NormalizedUserName == name));
        }

        if (following)
        {
            var followed = access.PeopleIFollow();
            publicTrips = publicTrips.Where(e => followed.Contains(e.UserId));
            visiblePosts = visiblePosts.Where(p => followed.Contains(p.UserId));
        }

        return await PageAsync(
            publicTrips.Select(e => new Entry { Id = e.Id, At = e.PublishedAtUtc ?? e.CreatedAtUtc, IsPost = false }),
            visiblePosts.Select(p => new Entry { Id = p.Id, At = p.CreatedAtUtc, IsPost = true }), skip, ct);
    }

    public Task<FeedPageDto> GetSavedAsync(int skip, CancellationToken ct = default)
    {
        // Só o que ainda posso ver: se a viagem ou o perfil passou a privado, deixa de aparecer
        var trips = access.VisibleTrips();
        var visiblePosts = access.VisiblePosts();
        return PageAsync(
            db.SavedTrips.Where(s => s.UserId == access.Me && trips.Any(e => e.Id == s.TripId))
                .Select(s => new Entry { Id = s.TripId, At = s.CreatedAtUtc, IsPost = false }),
            db.SavedPosts.Where(s => s.UserId == access.Me && visiblePosts.Any(p => p.Id == s.PostId))
                .Select(s => new Entry { Id = s.PostId, At = s.CreatedAtUtc, IsPost = true }), skip, ct);
    }

    public async Task<bool> SetSavedAsync(Guid tripId, bool saved, CancellationToken ct = default)
    {
        if (!await access.VisibleTrips().AnyAsync(e => e.Id == tripId, ct))
            return false;

        if (!saved)
        {
            await db.SavedTrips.Where(s => s.TripId == tripId && s.UserId == access.Me).ExecuteDeleteAsync(ct);
        }
        else if (!await db.SavedTrips.AnyAsync(s => s.TripId == tripId && s.UserId == access.Me, ct))
        {
            db.SavedTrips.Add(new SavedTrip { TripId = tripId, UserId = access.Me });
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

    /// <summary>Uma viagem ou uma publicação, e a data que a ordena.</summary>
    private sealed class Entry
    {
        public Guid Id { get; init; }
        public DateTime At { get; init; }
        public bool IsPost { get; init; }
    }

    /// <summary>
    /// Uma página com as viagens e as publicações misturadas, das mais recentes para as mais antigas.
    /// Quem chama já filtrou o que posso ver. Primeiro lê só os ids e as datas; depois, o conteúdo das
    /// que cabem nesta página.
    /// </summary>
    private async Task<FeedPageDto> PageAsync(IQueryable<Entry> tripEntries, IQueryable<Entry> postEntries, int skip, CancellationToken ct)
    {
        var page = await tripEntries.Concat(postEntries)
            .OrderByDescending(x => x.At)
            .ThenByDescending(x => x.Id)
            .Skip(Math.Max(skip, 0))
            .Take(PageSize + 1) // mais uma: diz se há outra página
            .ToListAsync(ct);

        var hasMore = page.Count > PageSize;
        page = page.Take(PageSize).ToList();

        var trips = await LoadTripsAsync(page.Where(x => !x.IsPost).Select(x => x.Id).ToList(), ct);
        var loadedPosts = await posts.LoadAsync(page.Where(x => x.IsPost).Select(x => x.Id).ToList(), ct);

        return new FeedPageDto(page
            .Select(x => new FeedItemDto(trips.GetValueOrDefault(x.Id), loadedPosts.GetValueOrDefault(x.Id)))
            .Where(i => i.Trip is not null || i.Post is not null) // apagada entretanto
            .ToList(), hasMore);
    }

    private async Task<Dictionary<Guid, FeedTripDto>> LoadTripsAsync(List<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
            return [];

        var me = access.Me;
        var trips = await db.Trips.IgnoreQueryFilters().AsNoTracking().Where(e => ids.Contains(e.Id)).ToListAsync(ct);
        var plans = await db.VacationPlans.IgnoreQueryFilters().AsNoTracking()
            .Where(p => ids.Contains(p.TripId))
            .ToDictionaryAsync(p => p.TripId, p => p.Content, ct);

        var likes = await db.TripLikes.AsNoTracking()
            .Where(l => ids.Contains(l.TripId))
            .GroupBy(l => l.TripId)
            .Select(g => new { g.Key, Count = g.Count(), Mine = g.Any(l => l.UserId == me) })
            .ToDictionaryAsync(x => x.Key, ct);

        var commentCounts = await db.TripComments.AsNoTracking()
            .Where(c => ids.Contains(c.TripId))
            .GroupBy(c => c.TripId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        // Os comentários mais recentes de cada viagem (poucas consultas pequenas: só as que têm comentários)
        var latest = new Dictionary<Guid, List<TripComment>>();
        foreach (var id in ids.Where(commentCounts.ContainsKey))
        {
            var newest = await db.TripComments.AsNoTracking()
                .Where(c => c.TripId == id)
                .OrderByDescending(c => c.CreatedAtUtc)
                .Take(LatestComments)
                .ToListAsync(ct);
            newest.Reverse(); // do mais antigo para o mais recente, como uma conversa
            latest[id] = newest;
        }

        var people = await access.PeopleAsync(
            trips.Select(e => e.UserId).Concat(latest.Values.SelectMany(list => list).Select(c => c.UserId)), ct);

        var saved = (await db.SavedTrips.Where(s => s.UserId == me && ids.Contains(s.TripId)).Select(s => s.TripId).ToListAsync(ct)).ToHashSet();

        var covers = new Dictionary<Guid, CoverDto?>();
        foreach (var trip in trips)
            covers[trip.Id] = await access.CoverAsync(trip, ct);

        return trips.Select(e =>
        {
            var plan = plans.TryGetValue(e.Id, out var content) ? VacationPlanService.Deserialize(content) : new VacationPlanDto();
            var like = likes.GetValueOrDefault(e.Id);
            return new FeedTripDto(
                e.Id,
                e.Title,
                e.StartDate,
                e.EndDate,
                e.Destination,
                people.GetValueOrDefault(e.UserId) ?? TripAccess.Unknown,
                e.UserId == me,
                DateTime.SpecifyKind(e.PublishedAtUtc ?? e.CreatedAtUtc, DateTimeKind.Utc),
                MapOnly(plan.Places),
                like?.Count ?? 0,
                like?.Mine ?? false,
                commentCounts.GetValueOrDefault(e.Id),
                latest.GetValueOrDefault(e.Id)?.Select(c => ToDto(c, e.UserId, people)).ToList() ?? [],
                saved.Contains(e.Id),
                covers[e.Id]);
        }).ToDictionary(t => t.Id);
    }

    /// <summary>What the map needs (no notes or links: the feed only shows the map).</summary>
    private static List<PlanPlaceDto> MapOnly(List<PlanPlaceDto> places) => places
        .Where(p => p.Latitude != 0 || p.Longitude != 0)
        .Take(MapPlaces)
        .Select(p => new PlanPlaceDto
        {
            Name = p.Name,
            Latitude = p.Latitude,
            Longitude = p.Longitude,
            Date = p.Date,
            EndDate = p.EndDate,
            Visited = p.Visited,
            Kind = p.Kind,
        })
        .ToList();

    public async Task<LikesDto?> SetLikeAsync(Guid tripId, bool like, CancellationToken ct = default)
    {
        var (ev, _) = await access.FindAsync(tripId, ct);
        if (ev is null)
            return null;

        var me = access.Me;
        if (like)
        {
            if (!await db.TripLikes.AnyAsync(l => l.TripId == tripId && l.UserId == me, ct))
            {
                db.TripLikes.Add(new TripLike { TripId = tripId, UserId = me });
                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    // Liked twice at the same time (two taps): the key keeps only one
                    db.ChangeTracker.Clear();
                }
            }
        }
        else
        {
            await db.TripLikes.Where(l => l.TripId == tripId && l.UserId == me).ExecuteDeleteAsync(ct);
        }

        return new LikesDto(
            await db.TripLikes.CountAsync(l => l.TripId == tripId, ct),
            like);
    }

    public async Task<IReadOnlyList<CommentDto>?> GetCommentsAsync(Guid tripId, CancellationToken ct = default)
    {
        var (ev, _) = await access.FindAsync(tripId, ct);
        if (ev is null)
            return null;

        var comments = await db.TripComments.AsNoTracking()
            .Where(c => c.TripId == tripId)
            .OrderBy(c => c.CreatedAtUtc)
            .ToListAsync(ct);
        var people = await access.PeopleAsync(comments.Select(c => c.UserId), ct);
        return comments.Select(c => ToDto(c, ev.UserId, people)).ToList();
    }

    public async Task<CommentResult> AddCommentAsync(Guid tripId, string? text, CancellationToken ct = default)
    {
        var (ev, _) = await access.FindAsync(tripId, ct);
        if (ev is null)
            return CommentResult.NotFound;

        if (CommentValidator.Validate(text) is { } error)
            return new CommentResult(SharingStatus.Invalid, Error: error);
        if (!await access.CanPublishAsync(ct))
            return new CommentResult(SharingStatus.Forbidden, Error: TripAccess.ConfirmEmailFirst);

        var comment = new TripComment { TripId = tripId, UserId = access.Me, Text = text!.Trim() };
        db.TripComments.Add(comment);
        await db.SaveChangesAsync(ct);

        var people = await access.PeopleAsync([comment.UserId], ct);
        return new CommentResult(SharingStatus.Ok, ToDto(comment, ev.UserId, people));
    }

    public async Task<CommentResult> DeleteCommentAsync(Guid tripId, Guid commentId, CancellationToken ct = default)
    {
        var (ev, _) = await access.FindAsync(tripId, ct);
        if (ev is null)
            return CommentResult.NotFound;

        var comment = await db.TripComments.FirstOrDefaultAsync(c => c.Id == commentId && c.TripId == tripId, ct);
        if (comment is null)
            return CommentResult.NotFound;

        if (comment.UserId != access.Me && ev.UserId != access.Me)
            return new CommentResult(SharingStatus.Forbidden, Error: "Só quem escreveu o comentário, ou o dono da viagem, o pode apagar.");

        db.TripComments.Remove(comment);
        await db.SaveChangesAsync(ct);
        return new CommentResult(SharingStatus.Ok);
    }

    private CommentDto ToDto(TripComment comment, Guid tripOwnerId, Dictionary<Guid, PersonDto> people) => new(
        comment.Id,
        people.GetValueOrDefault(comment.UserId) ?? TripAccess.Unknown,
        comment.Text,
        DateTime.SpecifyKind(comment.CreatedAtUtc, DateTimeKind.Utc),
        comment.UserId == access.Me || tripOwnerId == access.Me);
}
