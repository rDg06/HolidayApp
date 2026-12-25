using Triply.Application.Services;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;
using Triply.Application;
using Triply.Application.Validation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Triply.Infrastructure.Email;
using Triply.Infrastructure.Identity;

namespace Triply.Infrastructure.Services;

internal sealed class TripSharingService(TriplyDbContext db, TripAccess access, UserManager<AppUser> users, IOptions<EmailOptions> email) : ITripSharingService
{
    public async Task<TripSharingDto?> GetAsync(Guid eventId, CancellationToken ct = default)
    {
        var (ev, role) = await access.FindAsync(eventId, ct);
        return ev is null ? null : await BuildAsync(ev, role, ct);
    }

    public async Task<SharingResult> SetPublicAsync(Guid eventId, bool isPublic, CancellationToken ct = default)
    {
        var (ev, role) = await access.FindAsync(eventId, ct);
        if (ev is null)
            return SharingResult.NotFound;
        if (role != TripRole.Owner)
            return SharingResult.OnlyOwner;
        if (ev.Type != EventType.Vacation)
            return SharingResult.Invalid("Só as férias podem ser partilhadas.");

        if (isPublic && !await access.CanPublishAsync(ct))
            return new(SharingStatus.Forbidden, Error: TripAccess.ConfirmEmailFirst);

        // Passar de privada a pública volta a pôr a viagem no topo do feed
        var publishedAt = isPublic && !ev.IsPublic ? DateTime.UtcNow : ev.PublishedAtUtc;
        await db.Events.IgnoreQueryFilters().Where(e => e.Id == eventId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(e => e.IsPublic, isPublic)
                .SetProperty(e => e.PublishedAtUtc, publishedAt), ct);
        ev.IsPublic = isPublic;
        ev.PublishedAtUtc = publishedAt;
        return new(SharingStatus.Ok, await BuildAsync(ev, role, ct));
    }

    public async Task<SharingResult> AddMemberAsync(Guid eventId, string? person, bool canEdit, CancellationToken ct = default)
    {
        var (ev, role) = await access.FindAsync(eventId, ct);
        if (ev is null)
            return SharingResult.NotFound;
        if (role != TripRole.Owner)
            return SharingResult.OnlyOwner;
        if (ev.Type != EventType.Vacation)
            return SharingResult.Invalid("Só as férias podem ser partilhadas.");

        var account = await FindPersonAsync(person);
        if (account is null)
            return SharingResult.Invalid(string.IsNullOrWhiteSpace(person)
                ? "Escreve o email ou o nome de utilizador da pessoa a adicionar."
                : "Não há nenhuma conta com esse email ou nome de utilizador. A pessoa tem de criar conta e confirmar o email primeiro.");
        if (account.Id == ev.UserId)
            return SharingResult.Invalid("És tu: a viagem já é tua.");
        if (await db.TripMembers.AnyAsync(m => m.EventId == eventId && m.UserId == account.Id, ct))
            return SharingResult.Invalid($"{account.DisplayName} já está nesta viagem.");

        if (account.OnlyTrustedCanAdd && !await access.TrustsMeAsync(account.Id, ct))
            return SharingResult.Invalid($"{account.DisplayName} só aceita convites de pessoas que já estão nas suas viagens.");

        db.TripMembers.Add(new TripMember { EventId = eventId, UserId = account.Id, CanEdit = canEdit });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Added twice at the same time: the key stops the second
            db.ChangeTracker.Clear();
        }

        return new(SharingStatus.Ok, await BuildAsync(ev, role, ct));
    }

    public async Task<SharingResult> SetMemberAsync(Guid eventId, string username, bool canEdit, CancellationToken ct = default)
    {
        var (ev, role) = await access.FindAsync(eventId, ct);
        if (ev is null)
            return SharingResult.NotFound;
        if (role != TripRole.Owner)
            return SharingResult.OnlyOwner;

        var userId = await UserIdOfAsync(username);
        var changed = userId is not null && await db.TripMembers
            .Where(m => m.EventId == eventId && m.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.CanEdit, canEdit), ct) > 0;

        return changed ? new(SharingStatus.Ok, await BuildAsync(ev, role, ct)) : SharingResult.Invalid("Essa pessoa não está nesta viagem.");
    }

    public async Task<SharingResult> RemoveMemberAsync(Guid eventId, string username, CancellationToken ct = default)
    {
        var (ev, role) = await access.FindAsync(eventId, ct);
        if (ev is null)
            return SharingResult.NotFound;

        var userId = await UserIdOfAsync(username);
        var leaving = userId is not null && userId == access.Me;
        if (role != TripRole.Owner && !leaving)
            return SharingResult.OnlyOwner;

        var removed = userId is not null && await db.TripMembers
            .Where(m => m.EventId == eventId && m.UserId == userId)
            .ExecuteDeleteAsync(ct) > 0;
        if (!removed)
            return SharingResult.Invalid("Essa pessoa não está nesta viagem.");

        // Whoever left may now only see it if it is public
        var (_, newRole) = await access.FindAsync(eventId, ct);
        return new(SharingStatus.Ok, newRole == TripRole.None ? null : await BuildAsync(ev, newRole, ct));
    }

    // ---------- Helpers ----------

    private async Task<TripSharingDto> BuildAsync(CalendarEvent ev, TripRole role, CancellationToken ct)
    {
        var members = await db.TripMembers.AsNoTracking()
            .Where(m => m.EventId == ev.Id)
            .OrderBy(m => m.AddedAtUtc)
            .ToListAsync(ct);
        var people = await access.PeopleAsync(members.Select(m => m.UserId).Append(ev.UserId), ct);

        // Quem só a vê por ser pública não recebe a lista de pessoas
        var list = role == TripRole.PublicViewer
            ? []
            : members.Where(m => people.ContainsKey(m.UserId))
                .Select(m => new TripMemberDto(people[m.UserId].Username, people[m.UserId].Name, m.CanEdit, people[m.UserId].AvatarUrl))
                .ToList();

        return new TripSharingDto(role, ev.IsPublic, people.GetValueOrDefault(ev.UserId) ?? TripAccess.Unknown, list)
        {
            OwnerIsPrivate = await db.Users.AnyAsync(u => u.Id == ev.UserId && u.IsPrivate, ct),
        };
    }

    /// <summary>Por email ("ana@mail.com") ou nome de utilizador ("ana.silva" ou "@ana.silva").</summary>
    private async Task<AppUser?> FindPersonAsync(string? person)
    {
        var text = (person ?? "").Trim();
        if (text.Length == 0)
            return null;

        if (!text.Contains('@') || text.StartsWith('@'))
            return await users.FindByNameAsync(AccountValidator.NormaliseUsername(text));

        // Por email, só contas com o email confirmado: quem se registou com o email de outra
        // pessoa não pode receber as viagens privadas que eram para ela
        var user = await users.FindByEmailAsync(AccountValidator.NormaliseEmail(text));
        if (user is { EmailConfirmed: false } && email.Value.Enabled)
            return null;

        // Quem se escondeu dá a mesma resposta que um email sem conta
        return user is { HideFromEmailSearch: true } && user.Id != access.Me ? null : user;
    }

    private async Task<Guid?> UserIdOfAsync(string username) =>
        (await users.FindByNameAsync(AccountValidator.NormaliseUsername(username)))?.Id;
}
