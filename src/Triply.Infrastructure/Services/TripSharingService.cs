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
    public async Task<TripSharingDto?> GetAsync(Guid tripId, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(tripId, ct);
        return trip is null ? null : await BuildAsync(trip, role, ct);
    }

    public async Task<SharingResult> SetPublicAsync(Guid tripId, bool isPublic, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(tripId, ct);
        if (trip is null)
            return SharingResult.NotFound;
        if (role != TripRole.Owner)
            return SharingResult.OnlyOwner;

        if (isPublic && !await access.CanPublishAsync(ct))
            return new(SharingStatus.Forbidden, Error: TripAccess.ConfirmEmailFirst);

        // Passar de privada a pública volta a pôr a viagem no topo do feed
        var publishedAt = isPublic && !trip.IsPublic ? DateTime.UtcNow : trip.PublishedAtUtc;
        await db.Trips.IgnoreQueryFilters().Where(t => t.Id == tripId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.IsPublic, isPublic)
                .SetProperty(t => t.PublishedAtUtc, publishedAt), ct);
        trip.IsPublic = isPublic;
        trip.PublishedAtUtc = publishedAt;
        return new(SharingStatus.Ok, await BuildAsync(trip, role, ct));
    }

    public async Task<SharingResult> AddMemberAsync(Guid tripId, string? person, bool canEdit, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(tripId, ct);
        if (trip is null)
            return SharingResult.NotFound;
        if (role != TripRole.Owner)
            return SharingResult.OnlyOwner;

        var account = await FindPersonAsync(person);
        if (account is null)
            return SharingResult.Invalid(string.IsNullOrWhiteSpace(person)
                ? "Escreve o email ou o nome de utilizador da pessoa a adicionar."
                : "Não há nenhuma conta com esse email ou nome de utilizador. A pessoa tem de criar conta e confirmar o email primeiro.");
        if (account.Id == trip.UserId)
            return SharingResult.Invalid("És tu: a viagem já é tua.");
        if (await db.TripMembers.AnyAsync(m => m.TripId == tripId && m.UserId == account.Id, ct))
            return SharingResult.Invalid($"{account.DisplayName} já está nesta viagem.");

        if (account.OnlyTrustedCanAdd && !await access.TrustsMeAsync(account.Id, ct))
            return SharingResult.Invalid($"{account.DisplayName} só aceita convites de pessoas que já estão nas suas viagens.");

        db.TripMembers.Add(new TripMember { TripId = tripId, UserId = account.Id, CanEdit = canEdit });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Adicionada duas vezes ao mesmo tempo: a chave só deixa ficar uma
            db.ChangeTracker.Clear();
        }

        return new(SharingStatus.Ok, await BuildAsync(trip, role, ct));
    }

    public async Task<SharingResult> SetMemberAsync(Guid tripId, string username, bool canEdit, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(tripId, ct);
        if (trip is null)
            return SharingResult.NotFound;
        if (role != TripRole.Owner)
            return SharingResult.OnlyOwner;

        var userId = await UserIdOfAsync(username);
        var changed = userId is not null && await db.TripMembers
            .Where(m => m.TripId == tripId && m.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.CanEdit, canEdit), ct) > 0;

        return changed ? new(SharingStatus.Ok, await BuildAsync(trip, role, ct)) : SharingResult.Invalid("Essa pessoa não está nesta viagem.");
    }

    public async Task<SharingResult> RemoveMemberAsync(Guid tripId, string username, CancellationToken ct = default)
    {
        var (trip, role) = await access.FindAsync(tripId, ct);
        if (trip is null)
            return SharingResult.NotFound;

        var userId = await UserIdOfAsync(username);
        var leaving = userId is not null && userId == access.Me;
        if (role != TripRole.Owner && !leaving)
            return SharingResult.OnlyOwner;

        var removed = userId is not null && await db.TripMembers
            .Where(m => m.TripId == tripId && m.UserId == userId)
            .ExecuteDeleteAsync(ct) > 0;
        if (!removed)
            return SharingResult.Invalid("Essa pessoa não está nesta viagem.");

        // As tarefas que eram dela ficam sem responsável
        await db.TripTasks.Where(t => t.TripId == tripId && t.AssignedToId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.AssignedToId, (Guid?)null), ct);

        // Quem saiu só a continua a ver se for pública
        var (_, newRole) = await access.FindAsync(tripId, ct);
        return new(SharingStatus.Ok, newRole == TripRole.None ? null : await BuildAsync(trip, newRole, ct));
    }

    // ---------- Auxiliares ----------

    private async Task<TripSharingDto> BuildAsync(Trip trip, TripRole role, CancellationToken ct)
    {
        var members = await db.TripMembers.AsNoTracking()
            .Where(m => m.TripId == trip.Id)
            .OrderBy(m => m.AddedAtUtc)
            .ToListAsync(ct);
        var people = await access.PeopleAsync(members.Select(m => m.UserId).Append(trip.UserId), ct);

        // Quem só a vê por ser pública não recebe a lista de pessoas
        var list = role == TripRole.PublicViewer
            ? []
            : members.Where(m => people.ContainsKey(m.UserId))
                .Select(m => new TripMemberDto(people[m.UserId].Username, people[m.UserId].Name, m.CanEdit, people[m.UserId].AvatarUrl))
                .ToList();

        return new TripSharingDto(role, trip.IsPublic, people.GetValueOrDefault(trip.UserId) ?? TripAccess.Unknown, list)
        {
            OwnerIsPrivate = await db.Users.AnyAsync(u => u.Id == trip.UserId && u.IsPrivate, ct),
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
