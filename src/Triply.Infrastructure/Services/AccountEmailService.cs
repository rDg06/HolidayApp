using System.Text;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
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
    IDataProtectionProvider dataProtection,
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

    public async Task<IReadOnlyList<string>> SendEmailChangeAsync(Guid userId, string? newEmail, string? password, CancellationToken ct = default)
    {
        if (!options.Value.Enabled)
            return ["Este servidor ainda não envia emails. Pede ajuda a quem gere o Triply."];
        if (!AccountValidator.IsValidEmail(newEmail))
            return ["Escreve um email válido."];
        if (await users.FindByIdAsync(userId.ToString()) is not { } user)
            return ["A conta já não existe."];
        if (!await users.CheckPasswordAsync(user, password ?? ""))
            return ["A password está errada."];

        var email = AccountValidator.NormaliseEmail(newEmail);
        if (email == user.Email)
            return ["Esse já é o email da tua conta."];
        if (await users.FindByEmailAsync(email) is not null)
            return ["Já existe uma conta com este email."];
        if (!TryReserve("change-email", user.Id))
            return ["Acabámos de te enviar um email. Espera um minuto antes de pedires outro."];

        // O email novo vai cifrado no link, junto com o código, para não ficar em históricos e registos
        var token = EmailChangeProtector.Protect($"{email}\n{await users.GenerateChangeEmailTokenAsync(user, email)}");
        queue.Enqueue(EmailTemplates.ConfirmEmailChange(email, user.DisplayName, Link("confirm-email-change", user.Id, token)));

        // Um email por confirmar pode ser de outra pessoa (enganos ao escrever): não a avisar
        if (user.EmailConfirmed)
            queue.Enqueue(EmailTemplates.EmailChangeRequested(user.Email!, user.DisplayName, $"{options.Value.PublicUrl.TrimEnd('/')}/forgot-password"));
        return [];
    }

    public async Task<IReadOnlyList<string>> ConfirmEmailChangeAsync(Guid userId, string? token, CancellationToken ct = default)
    {
        if (Decode(token) is not { } code || await users.FindByIdAsync(userId.ToString()) is not { } user)
            return [InvalidLink];

        string[] parts;
        try
        {
            parts = EmailChangeProtector.Unprotect(code).Split('\n', 2);
        }
        catch (CryptographicException)
        {
            return [InvalidLink]; // link cortado ou alterado
        }

        var result = await users.ChangeEmailAsync(user, parts[0], parts[1]);
        return result.Succeeded ? []
            : result.Errors.Select(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken) ? InvalidLink : e.Description).ToList();
    }

    private IDataProtector EmailChangeProtector => dataProtection.CreateProtector("Triply.EmailChange");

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
