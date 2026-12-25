using Triply.Application.Services;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;
using Triply.Application;
using Triply.Application.Validation;
using Microsoft.EntityFrameworkCore;

namespace Triply.Infrastructure.Services;

internal sealed class FeedService(TriplyDbContext db, TripAccess access) : IFeedService
{
    public const int PageSize = 10;

    /// <summary>Newest comments shown under each trip on the feed (the rest open on request).</summary>
    public const int LatestComments = 2;

    /// <summary>Places sent for each trip's map (enough to see the trip; keeps the feed light).</summary>
    private const int MapPlaces = 60;

    public async Task<FeedPageDto> GetFeedAsync(int skip, string? username = null, CancellationToken ct = default)
    {
        var me = access.Me;
        var visiblePeople = access.VisiblePeople();
        var publicTrips = db.Events.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.IsPublic && e.Type == EventType.Vacation && visiblePeople.Contains(e.UserId));
        if (username is not null)
        {
            var name = AccountValidator.NormaliseUsername(username).ToUpperInvariant();
            publicTrips = publicTrips.Where(e => db.Users.Any(u => u.Id == e.UserId && u.NormalizedUserName == name));
        }

        var trips = await publicTrips
            .OrderByDescending(e => e.PublishedAtUtc ?? e.CreatedAtUtc)
            .ThenByDescending(e => e.Id)
            .Skip(Math.Max(skip, 0))
            .Take(PageSize + 1) // one more: tells whether there is another page
            .ToListAsync(ct);

        var hasMore = trips.Count > PageSize;
        trips = trips.Take(PageSize).ToList();
        if (trips.Count == 0)
            return new FeedPageDto([], false);

        var ids = trips.Select(e => e.Id).ToList();
        var plans = await db.VacationPlans.IgnoreQueryFilters().AsNoTracking()
            .Where(p => ids.Contains(p.EventId))
            .ToDictionaryAsync(p => p.EventId, p => p.Content, ct);

        var likes = await db.TripLikes.AsNoTracking()
            .Where(l => ids.Contains(l.EventId))
            .GroupBy(l => l.EventId)
            .Select(g => new { g.Key, Count = g.Count(), Mine = g.Any(l => l.UserId == me) })
            .ToDictionaryAsync(x => x.Key, ct);

        var commentCounts = await db.TripComments.AsNoTracking()
            .Where(c => ids.Contains(c.EventId))
            .GroupBy(c => c.EventId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        // The newest comments of each trip (a few small queries: only trips that have comments)
        var latest = new Dictionary<Guid, List<TripComment>>();
        foreach (var id in ids.Where(commentCounts.ContainsKey))
        {
            var newest = await db.TripComments.AsNoTracking()
                .Where(c => c.EventId == id)
                .OrderByDescending(c => c.CreatedAtUtc)
                .Take(LatestComments)
                .ToListAsync(ct);
            newest.Reverse(); // oldest first, like a conversation
            latest[id] = newest;
        }

        var people = await access.PeopleAsync(
            trips.Select(e => e.UserId).Concat(latest.Values.SelectMany(list => list).Select(c => c.UserId)), ct);

        return new FeedPageDto(trips.Select(e =>
        {
            var plan = plans.TryGetValue(e.Id, out var content) ? VacationPlanService.Deserialize(content) : new VacationPlanDto();
            var like = likes.GetValueOrDefault(e.Id);
            return new FeedTripDto(
                e.Id,
                e.Title,
                e.StartDate,
                e.EndDate,
                plan.Destination,
                people.GetValueOrDefault(e.UserId) ?? TripAccess.Unknown,
                e.UserId == me,
                DateTime.SpecifyKind(e.PublishedAtUtc ?? e.CreatedAtUtc, DateTimeKind.Utc),
                MapOnly(plan.Places),
                like?.Count ?? 0,
                like?.Mine ?? false,
                commentCounts.GetValueOrDefault(e.Id),
                latest.GetValueOrDefault(e.Id)?.Select(c => ToDto(c, e.UserId, people)).ToList() ?? []);
        }).ToList(), hasMore);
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

    public async Task<TripLikesDto?> SetLikeAsync(Guid eventId, bool like, CancellationToken ct = default)
    {
        var (ev, _) = await access.FindAsync(eventId, ct);
        if (ev is null)
            return null;

        var me = access.Me;
        if (like)
        {
            if (!await db.TripLikes.AnyAsync(l => l.EventId == eventId && l.UserId == me, ct))
            {
                db.TripLikes.Add(new TripLike { EventId = eventId, UserId = me });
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
            await db.TripLikes.Where(l => l.EventId == eventId && l.UserId == me).ExecuteDeleteAsync(ct);
        }

        return new TripLikesDto(
            await db.TripLikes.CountAsync(l => l.EventId == eventId, ct),
            like);
    }

    public async Task<IReadOnlyList<TripCommentDto>?> GetCommentsAsync(Guid eventId, CancellationToken ct = default)
    {
        var (ev, _) = await access.FindAsync(eventId, ct);
        if (ev is null)
            return null;

        var comments = await db.TripComments.AsNoTracking()
            .Where(c => c.EventId == eventId)
            .OrderBy(c => c.CreatedAtUtc)
            .ToListAsync(ct);
        var people = await access.PeopleAsync(comments.Select(c => c.UserId), ct);
        return comments.Select(c => ToDto(c, ev.UserId, people)).ToList();
    }

    public async Task<CommentResult> AddCommentAsync(Guid eventId, string? text, CancellationToken ct = default)
    {
        var (ev, _) = await access.FindAsync(eventId, ct);
        if (ev is null)
            return CommentResult.NotFound;

        if (TripCommentValidator.Validate(text) is { } error)
            return new CommentResult(SharingStatus.Invalid, Error: error);
        if (!await access.CanPublishAsync(ct))
            return new CommentResult(SharingStatus.Forbidden, Error: TripAccess.ConfirmEmailFirst);

        var comment = new TripComment { EventId = eventId, UserId = access.Me, Text = text!.Trim() };
        db.TripComments.Add(comment);
        await db.SaveChangesAsync(ct);

        var people = await access.PeopleAsync([comment.UserId], ct);
        return new CommentResult(SharingStatus.Ok, ToDto(comment, ev.UserId, people));
    }

    public async Task<CommentResult> DeleteCommentAsync(Guid eventId, Guid commentId, CancellationToken ct = default)
    {
        var (ev, _) = await access.FindAsync(eventId, ct);
        if (ev is null)
            return CommentResult.NotFound;

        var comment = await db.TripComments.FirstOrDefaultAsync(c => c.Id == commentId && c.EventId == eventId, ct);
        if (comment is null)
            return CommentResult.NotFound;

        if (comment.UserId != access.Me && ev.UserId != access.Me)
            return new CommentResult(SharingStatus.Forbidden, Error: "Só quem escreveu o comentário, ou o dono da viagem, o pode apagar.");

        db.TripComments.Remove(comment);
        await db.SaveChangesAsync(ct);
        return new CommentResult(SharingStatus.Ok);
    }

    private TripCommentDto ToDto(TripComment comment, Guid tripOwnerId, Dictionary<Guid, PersonDto> people) => new(
        comment.Id,
        people.GetValueOrDefault(comment.UserId) ?? TripAccess.Unknown,
        comment.Text,
        DateTime.SpecifyKind(comment.CreatedAtUtc, DateTimeKind.Utc),
        comment.UserId == access.Me || tripOwnerId == access.Me);
}
