using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Triply.Application.Services;
using Triply.Application.Validation;
using Triply.Infrastructure.Identity;
using Triply.Infrastructure.Persistence;
using Triply.Infrastructure.Storage;

namespace Triply.Infrastructure.Services;

/// <summary>Contas sobre o ASP.NET Core Identity (<see cref="UserManager{TUser}"/>).</summary>
internal sealed class AccountService(
    TriplyDbContext db,
    UserManager<AppUser> users,
    AccountEmailService emails,
    IFileStorageService storage,
    TripAccess access,
    ILogger<AccountService> logger) : IAccountService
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
            ? AccountResult.Ok(user.Id, await ToDtoAsync(user, ct))
            : AccountResult.Failed(result.Errors.Select(e => e.Description));
    }

    public async Task<AccountDto?> GetAsync(Guid userId, CancellationToken ct = default) =>
        await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct) is { } user
            ? await ToDtoAsync(user, ct)
            : null;

    public async Task<AccountResult> RenameAsync(Guid userId, string? name, CancellationToken ct = default)
    {
        var errors = AccountValidator.ValidateName(name);
        if (errors.Count > 0)
            return AccountResult.Failed(errors);

        if (await users.FindByIdAsync(userId.ToString()) is not { } user)
            return AccountResult.Failed(NoLongerExists);

        user.DisplayName = name!.Trim();
        return await DoneAsync(user, await users.UpdateAsync(user), ct);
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
        return await DoneAsync(user, await users.UpdateAsync(user), ct);
    }

    public async Task<AccountResult> UpdatePrivacyAsync(Guid userId, PrivacyDto privacy, CancellationToken ct = default)
    {
        if (await users.FindByIdAsync(userId.ToString()) is not { } user)
            return AccountResult.Failed(NoLongerExists);

        user.IsPrivate = privacy.PrivateProfile;
        user.HideFromEmailSearch = privacy.HideFromEmailSearch;
        user.OnlyTrustedCanAdd = privacy.OnlyTrustedCanAdd;
        return await DoneAsync(user, await users.UpdateAsync(user), ct);
    }

    public async Task<ProfileDto?> GetProfileAsync(string? username, CancellationToken ct = default)
    {
        var name = users.NormalizeName(AccountValidator.NormaliseUsername(username));
        var user = await db.Users.AsNoTracking()
            .Where(u => u.NormalizedUserName == name)
            .Select(u => new { u.Id, u.UserName, u.DisplayName, u.Bio, u.CountryCode, u.CreatedAt, u.AvatarUrl, u.IsPrivate })
            .FirstOrDefaultAsync(ct);
        if (user is null)
            return null;

        var avatar = await AvatarUrlAsync(user.AvatarUrl, ct);
        var isMe = user.Id == access.Me;
        if (!await access.CanSeeProfileAsync(user.Id, ct))
            return new ProfileDto(user.UserName ?? "", user.DisplayName, null, null, null, 0, false, avatar, IsPrivate: true, IsHidden: true);

        // Só conta o que qualquer pessoa pode ver: o número de viagens privadas não se revela
        var trips = await db.Events.IgnoreQueryFilters()
            .CountAsync(e => e.UserId == user.Id && e.IsPublic && e.Type == EventType.Vacation, ct);

        return new ProfileDto(user.UserName ?? "", user.DisplayName, user.Bio, user.CountryCode,
            DateOnly.FromDateTime(user.CreatedAt.UtcDateTime), trips, isMe, avatar, user.IsPrivate);
    }

    public async Task<AccountResult> SetAvatarAsync(Guid userId, byte[] file, CancellationToken ct = default)
    {
        if (await users.FindByIdAsync(userId.ToString()) is not { } user)
            return AccountResult.Failed(NoLongerExists);

        var (image, error) = await AvatarImage.CreateAsync(file, ct);
        if (image is null)
            return AccountResult.Failed(error!);

        // Nome novo a cada fotografia: o browser pode guardá-la, e não se adivinha a partir da conta
        var key = $"avatars/{Guid.NewGuid():N}.{AvatarImage.Extension}";
        await storage.UploadAsync(key, new MemoryStream(image), AvatarImage.ContentType, ct);
        return await ReplaceAvatarAsync(user, key, ct);
    }

    public async Task<AccountResult> RemoveAvatarAsync(Guid userId, CancellationToken ct = default) =>
        await users.FindByIdAsync(userId.ToString()) is { } user
            ? await ReplaceAvatarAsync(user, null, ct)
            : AccountResult.Failed(NoLongerExists);

    /// <summary>Guarda a chave nova e só depois apaga o ficheiro que deixou de ser usado.</summary>
    private async Task<AccountResult> ReplaceAvatarAsync(AppUser user, string? key, CancellationToken ct)
    {
        var previous = user.AvatarUrl;
        user.AvatarUrl = key;

        var saved = false;
        try
        {
            var result = await users.UpdateAsync(user);
            saved = result.Succeeded;
            return await DoneAsync(user, result, ct);
        }
        finally
        {
            await DeleteFileAsync(saved ? previous : key);
        }
    }

    /// <summary>Se falhar, fica um ficheiro a mais no disco, mas a conta está certa: basta registar.</summary>
    private async Task DeleteFileAsync(string? key)
    {
        if (key is null)
            return;
        try
        {
            await storage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Não foi possível apagar o ficheiro {Key}.", key);
        }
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
            return AccountResult.Ok(user.Id, await ToDtoAsync(user, ct));

        // UpdateAsync e não SetUserNameAsync: este muda o security stamp e terminava a sessão
        user.UserName = clean;
        return await DoneAsync(user, await users.UpdateAsync(user), ct);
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
        return await DoneAsync(user, result, ct);
    }

    public async Task DeleteAsync(Guid userId, CancellationToken ct = default)
    {
        if (await users.FindByIdAsync(userId.ToString()) is { } user && (await users.DeleteAsync(user)).Succeeded)
            await DeleteFileAsync(user.AvatarUrl);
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
                avatarUrl = await AvatarUrlAsync(user.AvatarUrl, ct),
                privacy = PrivacyOf(user),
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

    private async Task<AccountDto> ToDtoAsync(AppUser user, CancellationToken ct) => new(
        user.DisplayName, user.Email ?? "", user.UserName, user.EmailConfirmed, user.Bio, user.CountryCode,
        await AvatarUrlAsync(user.AvatarUrl, ct))
    {
        Privacy = PrivacyOf(user),
    };

    private static PrivacyDto PrivacyOf(AppUser user) => new(user.IsPrivate, user.HideFromEmailSearch, user.OnlyTrustedCanAdd);

    private async Task<string?> AvatarUrlAsync(string? key, CancellationToken ct) =>
        key is null ? null : await storage.GetReadUrlAsync(key, ct);

    private async Task<AccountResult> DoneAsync(AppUser user, IdentityResult result, CancellationToken ct) =>
        result.Succeeded
            ? AccountResult.Ok(user.Id, await ToDtoAsync(user, ct))
            : AccountResult.Failed(result.Errors.Select(e => e.Description));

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
