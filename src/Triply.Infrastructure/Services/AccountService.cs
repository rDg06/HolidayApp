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
        var result = await users.UpdateAsync(user);

        // Num perfil público qualquer pessoa pode seguir: os pedidos à espera ficam aceites
        if (result.Succeeded && !user.IsPrivate)
            await db.Follows.Where(f => f.FollowingId == userId && !f.IsApproved)
                .ExecuteUpdateAsync(s => s.SetProperty(f => f.IsApproved, true), ct);
        return await DoneAsync(user, result, ct);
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
        var follow = await access.FollowStateAsync(user.Id, ct);
        if (!await access.CanSeeProfileAsync(user.Id, ct))
            return new ProfileDto(user.UserName ?? "", user.DisplayName, null, null, null, 0, false, avatar, IsPrivate: true, IsHidden: true, Follow: follow);

        // Só conta o que qualquer pessoa pode ver: o número de viagens privadas não se revela
        var trips = await db.Trips.IgnoreQueryFilters().CountAsync(t => t.UserId == user.Id && t.IsPublic, ct);

        return new ProfileDto(user.UserName ?? "", user.DisplayName, user.Bio, user.CountryCode,
            DateOnly.FromDateTime(user.CreatedAt.UtcDateTime), trips, isMe, avatar, user.IsPrivate,
            Posts: await db.Posts.CountAsync(p => p.UserId == user.Id, ct),
            Followers: await db.Follows.CountAsync(f => f.FollowingId == user.Id && f.IsApproved, ct),
            Following: await db.Follows.CountAsync(f => f.FollowerId == user.Id && f.IsApproved, ct),
            Follow: follow);
    }

    public async Task<AccountResult> SetAvatarAsync(Guid userId, byte[] file, CancellationToken ct = default)
    {
        if (await users.FindByIdAsync(userId.ToString()) is not { } user)
            return AccountResult.Failed(NoLongerExists);

        var (image, error) = await AvatarImage.CreateAsync(file, ct);
        if (image is null)
            return AccountResult.Failed(error!);

        // Nome novo a cada fotografia: o browser pode guardá-la, e não se adivinha a partir da conta
        var key = $"avatars/{Guid.NewGuid():N}.{UploadedImage.Extension}";
        await storage.UploadAsync(key, new MemoryStream(image), UploadedImage.ContentType, ct);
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
            await StoredFiles.DeleteAsync(storage, logger, [saved ? previous : key]);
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
        if (await users.FindByIdAsync(userId.ToString()) is not { } user)
            return;

        // As foreign keys apagam as linhas, mas os ficheiros têm de ser apagados aqui
        var photos = await db.PostMedia.AsNoTracking().Where(m => m.UserId == userId).ToListAsync(ct);
        var covers = await db.Trips.IgnoreQueryFilters().AsNoTracking().Where(t => t.UserId == userId && t.CoverKey != null)
            .Select(t => new { t.CoverKey, t.CoverThumbnailKey }).ToListAsync(ct);
        if (!(await users.DeleteAsync(user)).Succeeded)
            return;
        await StoredFiles.DeleteAsync(storage, logger, [user.AvatarUrl, .. covers.SelectMany(c => new[] { c.CoverKey, c.CoverThumbnailKey })]);
        await DraftPhotos.DeleteFilesAsync(storage, logger, photos);
    }

    public async Task<object?> ExportAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
            return null;

        var events = await db.Events.IgnoreQueryFilters().AsNoTracking().Where(e => e.UserId == userId)
            .OrderBy(e => e.StartDate).ToListAsync(ct);
        var trips = await db.Trips.IgnoreQueryFilters().AsNoTracking().Where(t => t.UserId == userId)
            .OrderBy(t => t.StartDate).ToListAsync(ct);
        var tripIds = trips.Select(t => t.Id).ToList();
        var plans = await TripPlans.LoadAsync(db, tripIds, ct);
        var budgets = (await db.TripBudgets.AsNoTracking().Where(b => tripIds.Contains(b.TripId)).ToListAsync(ct)).ToLookup(b => b.TripId);
        var expenses = (await db.TripExpenses.AsNoTracking().Where(e => tripIds.Contains(e.TripId)).OrderBy(e => e.CreatedAtUtc).ToListAsync(ct)).ToLookup(e => e.TripId);

        var covers = new Dictionary<Guid, string>();
        foreach (var trip in trips.Where(t => t.CoverKey is not null))
            covers[trip.Id] = await storage.GetReadUrlAsync(trip.CoverKey!, ct);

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
            }),
            trips = trips.Select(t => new
            {
                t.Id,
                t.Title,
                t.StartDate,
                t.EndDate,
                t.Destination,
                t.CountryCode,
                t.Currency,
                t.Description,
                CoverUrl = covers.GetValueOrDefault(t.Id),
                t.Landscape,
                t.Notes,
                t.IsPublic,
                t.PublishedAtUtc,
                Plan = plans.GetValueOrDefault(t.Id),
                Budget = budgets[t.Id].Select(b => new { b.Category, b.Amount, b.Notes }),
                Expenses = expenses[t.Id].Select(e => new { e.Category, e.Description, e.Amount, e.Currency, e.Rate, e.Date, PaidByMe = e.PaidById == userId, e.CreatedAtUtc }),
            }),
            // As que paguei, dividi ou registei nas viagens dos outros
            expensesInOtherTrips = await db.TripExpenses.AsNoTracking()
                .Where(e => (e.PaidById == userId || e.CreatedById == userId || e.SplitBetween.Contains(userId)) && !tripIds.Contains(e.TripId))
                .OrderBy(e => e.CreatedAtUtc)
                .Select(e => new { e.TripId, e.Category, e.Description, e.Amount, e.Currency, e.Date, PaidByMe = e.PaidById == userId, e.CreatedAtUtc })
                .ToListAsync(ct),
            // Os acertos de contas que fiz ou recebi
            payments = await db.TripPayments.AsNoTracking().Where(p => p.FromId == userId || p.ToId == userId)
                .OrderBy(p => p.Date)
                .Select(p => new { p.TripId, p.Amount, p.Date, Received = p.ToId == userId })
                .ToListAsync(ct),
            visitedPlaces = await db.VisitedPlaces.IgnoreQueryFilters().AsNoTracking().Where(p => p.UserId == userId)
                .OrderByDescending(p => p.Year)
                .Select(p => new { p.Name, p.Country, p.Year, p.Latitude, p.Longitude })
                .ToListAsync(ct),
            // Quem sigo e quem me segue, incluindo os pedidos por aceitar
            following = await db.Follows.AsNoTracking().Where(f => f.FollowerId == userId)
                .OrderBy(f => f.CreatedAtUtc)
                .Join(db.Users, f => f.FollowingId, u => u.Id, (f, u) => new { u.UserName, f.IsApproved, f.CreatedAtUtc })
                .ToListAsync(ct),
            followers = await db.Follows.AsNoTracking().Where(f => f.FollowingId == userId)
                .OrderBy(f => f.CreatedAtUtc)
                .Join(db.Users, f => f.FollowerId, u => u.Id, (f, u) => new { u.UserName, f.IsApproved, f.CreatedAtUtc })
                .ToListAsync(ct),
            posts = await ExportPostsAsync(userId, ct),
            postComments = await db.PostComments.AsNoTracking().Where(c => c.UserId == userId)
                .OrderBy(c => c.CreatedAtUtc)
                .Select(c => new { c.PostId, c.Text, c.CreatedAtUtc })
                .ToListAsync(ct),
            postLikes = await db.PostLikes.AsNoTracking().Where(l => l.UserId == userId)
                .OrderBy(l => l.CreatedAtUtc)
                .Select(l => new { l.PostId, l.CreatedAtUtc })
                .ToListAsync(ct),
            savedPosts = await db.SavedPosts.AsNoTracking().Where(s => s.UserId == userId)
                .OrderBy(s => s.CreatedAtUtc)
                .Select(s => new { s.PostId, s.CreatedAtUtc })
                .ToListAsync(ct),
            savedTrips = await db.SavedTrips.AsNoTracking().Where(s => s.UserId == userId)
                .OrderBy(s => s.CreatedAtUtc)
                .Select(s => new { TripId = s.TripId, s.CreatedAtUtc })
                .ToListAsync(ct),
            // O que escrevi e de que gostei nas viagens (minhas e dos outros)
            comments = await db.TripComments.AsNoTracking().Where(c => c.UserId == userId)
                .OrderBy(c => c.CreatedAtUtc)
                .Select(c => new { TripId = c.TripId, c.Text, c.CreatedAtUtc })
                .ToListAsync(ct),
            likes = await db.TripLikes.AsNoTracking().Where(l => l.UserId == userId)
                .OrderBy(l => l.CreatedAtUtc)
                .Select(l => new { TripId = l.TripId, l.CreatedAtUtc })
                .ToListAsync(ct),
        };
    }

    /// <summary>As minhas publicações, com os endereços das fotografias.</summary>
    private async Task<List<object>> ExportPostsAsync(Guid userId, CancellationToken ct)
    {
        var photos = (await db.PostMedia.AsNoTracking().Where(m => m.UserId == userId && m.PostId != null)
            .OrderBy(m => m.SortOrder).ToListAsync(ct)).ToLookup(m => m.PostId!.Value);

        var result = new List<object>();
        foreach (var post in await db.Posts.AsNoTracking().Where(p => p.UserId == userId).OrderBy(p => p.CreatedAtUtc).ToListAsync(ct))
        {
            var urls = new List<string>();
            foreach (var photo in photos[post.Id])
                urls.Add(await storage.GetReadUrlAsync(photo.StorageKey, ct));
            result.Add(new { post.Id, post.Caption, TripId = post.TripId, post.CreatedAtUtc, Photos = urls });
        }
        return result;
    }

    private async Task<AccountDto> ToDtoAsync(AppUser user, CancellationToken ct) => new(
        user.DisplayName, user.Email ?? "", user.UserName, user.EmailConfirmed, user.Bio, user.CountryCode,
        await AvatarUrlAsync(user.AvatarUrl, ct))
    {
        Privacy = PrivacyOf(user),
        FollowRequests = await db.Follows.CountAsync(f => f.FollowingId == user.Id && !f.IsApproved, ct),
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
