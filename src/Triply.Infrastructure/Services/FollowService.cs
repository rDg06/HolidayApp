using Microsoft.EntityFrameworkCore;
using Triply.Application.Validation;
using Triply.Domain.Entities;
using Triply.Infrastructure.Identity;
using Triply.Infrastructure.Persistence;

namespace Triply.Infrastructure.Services;

internal sealed class FollowService(TriplyDbContext db, TripAccess access) : IFollowService
{
    public const int PageSize = 30;

    public async Task<ServiceResult<FollowDto>> FollowAsync(string username, CancellationToken ct = default)
    {
        if (await FindAsync(username, ct) is not { } person)
            return ServiceResult<FollowDto>.NotFound;
        if (person.Id == access.Me)
            return ServiceResult<FollowDto>.Invalid("Não te podes seguir a ti.");
        if (!await access.CanPublishAsync(ct))
            return ServiceResult<FollowDto>.Forbidden(TripAccess.ConfirmEmailFirst);

        if (!await db.Follows.AnyAsync(f => f.FollowerId == access.Me && f.FollowingId == person.Id, ct))
        {
            db.Follows.Add(new Follow { FollowerId = access.Me, FollowingId = person.Id, IsApproved = !person.IsPrivate });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear(); // dois toques ao mesmo tempo: a chave só deixa ficar um
            }
        }

        return ServiceResult<FollowDto>.Ok(await StateAsync(person.Id, ct));
    }

    public async Task<ServiceResult<FollowDto>> UnfollowAsync(string username, CancellationToken ct = default)
    {
        if (await FindAsync(username, ct) is not { } person)
            return ServiceResult<FollowDto>.NotFound;

        await db.Follows.Where(f => f.FollowerId == access.Me && f.FollowingId == person.Id).ExecuteDeleteAsync(ct);
        return ServiceResult<FollowDto>.Ok(await StateAsync(person.Id, ct));
    }

    public async Task<PeoplePageDto?> GetFollowersAsync(string username, int skip, CancellationToken ct = default) =>
        await FindVisibleAsync(username, ct) is { } id
            ? await PageAsync(db.Follows.Where(f => f.FollowingId == id && f.IsApproved)
                .OrderByDescending(f => f.CreatedAtUtc).ThenBy(f => f.FollowerId).Select(f => f.FollowerId), skip, ct)
            : null;

    public async Task<PeoplePageDto?> GetFollowingAsync(string username, int skip, CancellationToken ct = default) =>
        await FindVisibleAsync(username, ct) is { } id
            ? await PageAsync(db.Follows.Where(f => f.FollowerId == id && f.IsApproved)
                .OrderByDescending(f => f.CreatedAtUtc).ThenBy(f => f.FollowingId).Select(f => f.FollowingId), skip, ct)
            : null;

    public Task<PeoplePageDto> GetRequestsAsync(int skip, CancellationToken ct = default) =>
        PageAsync(db.Follows.Where(f => f.FollowingId == access.Me && !f.IsApproved)
            .OrderBy(f => f.CreatedAtUtc).ThenBy(f => f.FollowerId).Select(f => f.FollowerId), skip, ct);

    public async Task<bool> AcceptAsync(string username, CancellationToken ct = default) =>
        await FindAsync(username, ct) is { } person
        && await db.Follows.Where(f => f.FollowerId == person.Id && f.FollowingId == access.Me && !f.IsApproved)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.IsApproved, true), ct) > 0;

    public async Task<bool> RemoveFollowerAsync(string username, CancellationToken ct = default) =>
        await FindAsync(username, ct) is { } person
        && await db.Follows.Where(f => f.FollowerId == person.Id && f.FollowingId == access.Me).ExecuteDeleteAsync(ct) > 0;

    private Task<AppUser?> FindAsync(string username, CancellationToken ct)
    {
        var name = AccountValidator.NormaliseUsername(username).ToUpperInvariant();
        return db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedUserName == name, ct);
    }

    private async Task<Guid?> FindVisibleAsync(string username, CancellationToken ct) =>
        await FindAsync(username, ct) is { } person && await access.CanSeeProfileAsync(person.Id, ct) ? person.Id : null;

    private async Task<FollowDto> StateAsync(Guid userId, CancellationToken ct) => new(await access.FollowStateAsync(userId, ct));

    private async Task<PeoplePageDto> PageAsync(IQueryable<Guid> ids, int skip, CancellationToken ct)
    {
        var page = await ids.Skip(Math.Max(skip, 0)).Take(PageSize + 1).ToListAsync(ct); // mais uma: diz se há outra página
        var hasMore = page.Count > PageSize;
        page = page.Take(PageSize).ToList();
        var people = await access.PeopleAsync(page, ct);
        return new PeoplePageDto(page.Where(people.ContainsKey).Select(id => people[id]).ToList(), hasMore);
    }
}
