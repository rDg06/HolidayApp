using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Triply.Application.Services;
using Triply.Application.Validation;
using Triply.Infrastructure.Identity;
using Triply.Infrastructure.Persistence;

namespace Triply.Infrastructure.Services;

/// <summary>Contas sobre o ASP.NET Core Identity (<see cref="UserManager{TUser}"/>).</summary>
internal sealed class AccountService(TriplyDbContext db, UserManager<AppUser> users, AccountEmailService emails) : IAccountService
{
    private const string NoLongerExists = "A conta já não existe.";

    public async Task<AccountResult> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        var errors = AccountValidator.ValidateNew(request.Name, request.Email, request.Password);
        var chosen = !string.IsNullOrWhiteSpace(request.Username);
        if (chosen)
            errors.AddRange(AccountValidator.ValidateUsername(request.Username));
        if (errors.Count > 0)
            return AccountResult.Failed(errors);

        var email = AccountValidator.NormaliseEmail(request.Email);
        var username = chosen
            ? AccountValidator.NormaliseUsername(request.Username)
            : await FreeUsernameAsync(AccountValidator.UsernameFromEmail(email), ct);

        var user = new AppUser { UserName = username, Email = email, DisplayName = request.Name.Trim() };
        var result = await users.CreateAsync(user, request.Password);
        return result.Succeeded
            ? AccountResult.Ok(user.Id, ToDto(user))
            : AccountResult.Failed(result.Errors.Select(e => e.Description));
    }

    public async Task<AccountDto?> GetAsync(Guid userId, CancellationToken ct = default) =>
        await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new AccountDto(u.DisplayName, u.Email ?? "", u.UserName, u.EmailConfirmed, u.Bio, u.CountryCode))
            .FirstOrDefaultAsync(ct);

    public async Task<AccountResult> RenameAsync(Guid userId, string? name, CancellationToken ct = default)
    {
        var errors = AccountValidator.ValidateName(name);
        if (errors.Count > 0)
            return AccountResult.Failed(errors);

        if (await users.FindByIdAsync(userId.ToString()) is not { } user)
            return AccountResult.Failed(NoLongerExists);

        user.DisplayName = name!.Trim();
        return Done(user, await users.UpdateAsync(user));
    }

    public async Task<AccountResult> UpdateProfileAsync(Guid userId, UpdateProfileRequest request, CancellationToken ct = default)
    {
        var errors = AccountValidator.ValidateProfile(request.Bio, request.CountryCode);
        if (errors.Count > 0)
            return AccountResult.Failed(errors);

        if (await users.FindByIdAsync(userId.ToString()) is not { } user)
            return AccountResult.Failed(NoLongerExists);

        user.Bio = string.IsNullOrWhiteSpace(request.Bio) ? null : request.Bio.Trim();
        user.CountryCode = string.IsNullOrWhiteSpace(request.CountryCode) ? null : request.CountryCode;
        return Done(user, await users.UpdateAsync(user));
    }

    public async Task<ProfileDto?> GetProfileAsync(string? username, Guid viewerId, CancellationToken ct = default)
    {
        var name = users.NormalizeName(AccountValidator.NormaliseUsername(username));
        var user = await db.Users.AsNoTracking()
            .Where(u => u.NormalizedUserName == name)
            .Select(u => new { u.Id, u.UserName, u.DisplayName, u.Bio, u.CountryCode, u.CreatedAt })
            .FirstOrDefaultAsync(ct);
        if (user is null)
            return null;

        // Só conta o que qualquer pessoa pode ver: o número de viagens privadas não se revela
        var trips = await db.Events.IgnoreQueryFilters()
            .CountAsync(e => e.UserId == user.Id && e.IsPublic && e.Type == EventType.Vacation, ct);

        return new ProfileDto(user.UserName ?? "", user.DisplayName, user.Bio, user.CountryCode,
            DateOnly.FromDateTime(user.CreatedAt.UtcDateTime), trips, user.Id == viewerId);
    }

    public async Task<AccountResult> ChangeUsernameAsync(Guid userId, string? username, CancellationToken ct = default)
    {
        var errors = AccountValidator.ValidateUsername(username);
        if (errors.Count > 0)
            return AccountResult.Failed(errors);

        if (await users.FindByIdAsync(userId.ToString()) is not { } user)
            return AccountResult.Failed(NoLongerExists);

        var clean = AccountValidator.NormaliseUsername(username);
        if (clean == user.UserName)
            return AccountResult.Ok(user.Id, ToDto(user));

        // UpdateAsync e não SetUserNameAsync: este muda o security stamp e terminava a sessão
        user.UserName = clean;
        return Done(user, await users.UpdateAsync(user));
    }

    public async Task<AccountResult> ChangePasswordAsync(Guid userId, string? current, string? replacement, CancellationToken ct = default)
    {
        var errors = AccountValidator.ValidatePassword(replacement);
        if (errors.Count > 0)
            return AccountResult.Failed(errors);

        if (await users.FindByIdAsync(userId.ToString()) is not { } user)
            return AccountResult.Failed(NoLongerExists);

        // O Identity verifica a password atual e muda o security stamp
        var result = await users.ChangePasswordAsync(user, current ?? "", replacement!);
        if (result.Succeeded)
            emails.NotifyPasswordChanged(user);
        return Done(user, result);
    }

    public async Task DeleteAsync(Guid userId, CancellationToken ct = default)
    {
        if (await users.FindByIdAsync(userId.ToString()) is { } user)
            await users.DeleteAsync(user);
    }

    public async Task<object?> ExportAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
            return null;

        var events = await db.Events.IgnoreQueryFilters().AsNoTracking().Where(e => e.UserId == userId)
            .OrderBy(e => e.StartDate).ToListAsync(ct);
        var plans = await db.VacationPlans.IgnoreQueryFilters().AsNoTracking().Where(p => p.UserId == userId)
            .ToDictionaryAsync(p => p.EventId, p => p.Content, ct);

        return new
        {
            exportedAt = DateTimeOffset.UtcNow,
            account = new
            {
                name = user.DisplayName,
                username = user.UserName,
                email = user.Email,
                user.EmailConfirmed,
                user.Bio,
                user.CountryCode,
                user.CreatedAt,
            },
            settings = await db.UserSettings.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId, ct),
            events = events.Select(e => new
            {
                e.Id,
                e.Title,
                e.StartDate,
                e.EndDate,
                Type = e.Type.ToString(),
                e.Notes,
                e.IsPublic,
                // O plano vai tal como está guardado (JSON)
                Plan = plans.TryGetValue(e.Id, out var content) ? System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(content) : (object?)null,
            }),
            visitedPlaces = await db.VisitedPlaces.IgnoreQueryFilters().AsNoTracking().Where(p => p.UserId == userId)
                .OrderByDescending(p => p.Year)
                .Select(p => new { p.Name, p.Country, p.Year, p.Latitude, p.Longitude })
                .ToListAsync(ct),
            // O que escrevi e de que gostei nas viagens (minhas e dos outros)
            comments = await db.TripComments.AsNoTracking().Where(c => c.UserId == userId)
                .OrderBy(c => c.CreatedAtUtc)
                .Select(c => new { TripId = c.EventId, c.Text, c.CreatedAtUtc })
                .ToListAsync(ct),
            likes = await db.TripLikes.AsNoTracking().Where(l => l.UserId == userId)
                .OrderBy(l => l.CreatedAtUtc)
                .Select(l => new { TripId = l.EventId, l.CreatedAtUtc })
                .ToListAsync(ct),
        };
    }

    private static AccountDto ToDto(AppUser user) => new(user.DisplayName, user.Email ?? "", user.UserName, user.EmailConfirmed, user.Bio, user.CountryCode);

    private static AccountResult Done(AppUser user, IdentityResult result) =>
        result.Succeeded ? AccountResult.Ok(user.Id, ToDto(user)) : AccountResult.Failed(result.Errors.Select(e => e.Description));

    /// <summary>O próprio nome se estiver livre, senão com um número no fim ("ana2", "ana3"…).</summary>
    private async Task<string> FreeUsernameAsync(string wanted, CancellationToken ct)
    {
        var taken = await db.Users.AsNoTracking()
            .Where(u => u.UserName != null && u.UserName.StartsWith(wanted))
            .Select(u => u.UserName!)
            .ToListAsync(ct);
        if (!taken.Contains(wanted))
            return wanted;

        var n = 2;
        while (taken.Contains($"{wanted}{n}"))
            n++;
        return $"{wanted}{n}";
    }
}
