using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Triply.Application.Validation;
using Triply.Infrastructure.Email;
using Triply.Infrastructure.Identity;

namespace Triply.Infrastructure.Services;

/// <summary>Links de confirmação de email e de recuperação de password, com os códigos do Identity.</summary>
internal sealed class AccountEmailService(
    UserManager<AppUser> users,
    EmailQueue queue,
    IMemoryCache cache,
    IOptions<EmailOptions> options) : IAccountEmailService
{
    private const string InvalidLink = "O link expirou ou já foi usado. Pede um novo.";

    /// <summary>Um email de cada tipo por minuto e por conta: ninguém consegue encher a caixa de correio de outra pessoa.</summary>
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(1);

    public async Task<bool> SendConfirmationAsync(Guid userId, CancellationToken ct = default)
    {
        if (!options.Value.Enabled || await users.FindByIdAsync(userId.ToString()) is not { EmailConfirmed: false } user)
            return true;
        if (!TryReserve("confirm", user.Id))
            return false;

        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        queue.Enqueue(EmailTemplates.ConfirmEmail(user.Email!, user.DisplayName, Link("confirm-email", user.Id, token)));
        return true;
    }

    public async Task<bool> SendPasswordResetAsync(string? email, CancellationToken ct = default)
    {
        if (!options.Value.Enabled)
            return false;
        if (!AccountValidator.IsValidEmail(email)
            || await users.FindByEmailAsync(AccountValidator.NormaliseEmail(email)) is not { } user
            || !TryReserve("reset", user.Id))
            return true;

        var token = await users.GeneratePasswordResetTokenAsync(user);
        queue.Enqueue(EmailTemplates.ResetPassword(user.Email!, user.DisplayName, Link("reset-password", user.Id, token)));
        return true;
    }

    public async Task<IReadOnlyList<string>> ConfirmAsync(Guid userId, string? token, CancellationToken ct = default)
    {
        if (Decode(token) is not { } code || await users.FindByIdAsync(userId.ToString()) is not { } user)
            return [InvalidLink];

        return (await users.ConfirmEmailAsync(user, code)).Succeeded ? [] : [InvalidLink];
    }

    public async Task<IReadOnlyList<string>> ResetPasswordAsync(Guid userId, string? token, string? password, CancellationToken ct = default)
    {
        var errors = AccountValidator.ValidatePassword(password);
        if (errors.Count > 0)
            return errors;
        if (Decode(token) is not { } code || await users.FindByIdAsync(userId.ToString()) is not { } user)
            return [InvalidLink];

        var result = await users.ResetPasswordAsync(user, code, password!);
        if (!result.Succeeded)
            return result.Errors.Select(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken) ? InvalidLink : e.Description).ToList();

        user.EmailConfirmed = true;
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        await users.UpdateAsync(user);
        NotifyPasswordChanged(user);
        return [];
    }

    /// <summary>Avisa o dono da conta. Se não foi ele, o link leva-o a escolher outra password.</summary>
    public void NotifyPasswordChanged(AppUser user)
    {
        if (options.Value.Enabled && user.Email is { } email)
            queue.Enqueue(EmailTemplates.PasswordChanged(email, user.DisplayName, $"{options.Value.PublicUrl.TrimEnd('/')}/forgot-password"));
    }

    private bool TryReserve(string kind, Guid userId)
    {
        var key = (nameof(AccountEmailService), kind, userId);
        if (cache.TryGetValue(key, out _))
            return false;
        cache.Set(key, true, Cooldown);
        return true;
    }

    /// <summary>O link leva o id da conta e não o email: os endereços ficam nos históricos e nos registos dos servidores.</summary>
    private string Link(string page, Guid userId, string token) =>
        $"{options.Value.PublicUrl.TrimEnd('/')}/{page}?user={userId}&token={WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token))}";

    private static string? Decode(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
        }
        catch (FormatException)
        {
            return null; // link cortado ou alterado
        }
    }
}
