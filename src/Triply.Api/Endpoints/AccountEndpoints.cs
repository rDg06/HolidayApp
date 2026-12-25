using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Triply.Api.Identity;
using Triply.Application.Validation;
using Triply.Infrastructure.Identity;

namespace Triply.Api.Endpoints;

/// <summary>A conta com sessão iniciada: consultar, alterar, descarregar os dados e apagar (RGPD).</summary>
public static class AccountEndpoints
{
    public static RouteGroupBuilder MapAccountEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/me").WithTags("Conta");

        // GET /api/me
        group.MapGet("/", async (ClaimsPrincipal user, IAccountService accounts, CancellationToken ct) =>
            UserId(user) is { } id && await accounts.GetAsync(id, ct) is { } account
                ? Results.Ok(account)
                : Results.NotFound());

        // GET /api/me/export — todos os dados da conta num ficheiro JSON
        group.MapGet("/export", async (ClaimsPrincipal user, IAccountService accounts, CancellationToken ct) =>
        {
            if (UserId(user) is not { } id || await accounts.ExportAsync(id, ct) is not { } data)
                return Results.NotFound();

            var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(data, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
            {
                WriteIndented = true,
                // Um ficheiro para pessoas lerem: os acentos ficam como estão (nunca vai dentro de HTML)
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            });
            return Results.File(json, "application/json", $"triply-dados-{DateTime.UtcNow:yyyy-MM-dd}.json");
        });

        // PUT /api/me — muda o nome
        group.MapPut("/", async (RenameAccountRequest request, ClaimsPrincipal user, IAccountService accounts, CancellationToken ct) =>
            UserId(user) is { } id
                ? ToResult(await accounts.RenameAsync(id, request.Name, ct), "Name")
                : Results.NotFound());

        // PUT /api/me/profile — biografia e país
        group.MapPut("/profile", async (UpdateProfileRequest request, ClaimsPrincipal user, IAccountService accounts, CancellationToken ct) =>
            UserId(user) is { } id
                ? ToResult(await accounts.UpdateProfileAsync(id, request, ct), "Profile")
                : Results.NotFound());

        // PUT /api/me/privacy — quem vê o perfil e quem me encontra
        group.MapPut("/privacy", async (PrivacyDto privacy, ClaimsPrincipal user, IAccountService accounts, CancellationToken ct) =>
            UserId(user) is { } id
                ? ToResult(await accounts.UpdatePrivacyAsync(id, privacy, ct), "Privacy")
                : Results.NotFound());

        // PUT /api/me/avatar — a fotografia vai no corpo do pedido, tal como está (sem multipart)
        group.MapPut("/avatar", async (HttpRequest request, ClaimsPrincipal user, IAccountService accounts, CancellationToken ct) =>
            UserId(user) is not { } id ? Results.NotFound()
            : await ReadBodyAsync(request, AvatarRules.MaxBytes, ct) is { } file
                ? ToResult(await accounts.SetAvatarAsync(id, file, ct), "Avatar")
                : Results.Problem(title: AvatarRules.TooLarge, statusCode: StatusCodes.Status413PayloadTooLarge))
        .RequireRateLimiting(AuthenticationSetup.UploadPolicy);

        // DELETE /api/me/avatar
        group.MapDelete("/avatar", async (ClaimsPrincipal user, IAccountService accounts, CancellationToken ct) =>
            UserId(user) is { } id
                ? ToResult(await accounts.RemoveAvatarAsync(id, ct), "Avatar")
                : Results.NotFound());

        // PUT /api/me/username — muda o nome de utilizador
        group.MapPut("/username", async (ChangeUsernameRequest request, ClaimsPrincipal user, IAccountService accounts, CancellationToken ct) =>
            UserId(user) is { } id
                ? ToResult(await accounts.ChangeUsernameAsync(id, request.Username, ct), "Username")
                : Results.NotFound());

        // POST /api/me/password — muda a password (pede a atual). As sessões noutros dispositivos
        // terminam; esta é renovada com o security stamp novo e continua aberta.
        group.MapPost("/password", async (ChangePasswordRequest request, ClaimsPrincipal principal, IAccountService accounts,
            UserManager<AppUser> users, SignInManager<AppUser> signIn, CancellationToken ct) =>
        {
            if (UserId(principal) is not { } id)
                return Results.NotFound();

            var result = await accounts.ChangePasswordAsync(id, request.Current, request.Replacement, ct);
            if (!result.Succeeded)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Password"] = [.. result.Errors] });

            if (await users.FindByIdAsync(id.ToString()) is { } user)
                await signIn.RefreshSignInAsync(user);
            return Results.NoContent();
        })
        .RequireRateLimiting(AuthenticationSetup.RateLimitPolicy); // pede a password: limitar tentativas

        // POST /api/me/email — envia um link para o email novo; o email só muda ao abri-lo
        group.MapPost("/email", async (ChangeEmailRequest request, ClaimsPrincipal user, IAccountEmailService emails, CancellationToken ct) =>
        {
            if (UserId(user) is not { } id)
                return Results.NotFound();
            var errors = await emails.SendEmailChangeAsync(id, request.NewEmail, request.Password, ct);
            return errors.Count == 0 ? Results.NoContent() : Results.BadRequest(new AuthErrorDto(errors));
        })
        .RequireRateLimiting(AuthenticationSetup.RateLimitPolicy);

        // POST /api/me/confirmation-email — volta a enviar o link de confirmação
        group.MapPost("/confirmation-email", async (ClaimsPrincipal user, IAccountEmailService emails, CancellationToken ct) =>
            UserId(user) is not { } id ? Results.NotFound()
            : await emails.SendConfirmationAsync(id, ct) ? Results.NoContent()
            : Results.Problem(title: "Acabámos de te enviar um email. Espera um minuto antes de pedires outro.",
                statusCode: StatusCodes.Status429TooManyRequests));

        // DELETE /api/me — apaga a conta e todos os dados, e termina a sessão
        group.MapDelete("/", async (ClaimsPrincipal user, IAccountService accounts, SignInManager<AppUser> signIn, CancellationToken ct) =>
        {
            if (UserId(user) is not { } id)
                return Results.NotFound();

            await accounts.DeleteAsync(id, ct);
            await signIn.SignOutAsync();
            return Results.NoContent();
        });

        return api;
    }

    /// <summary>O corpo do pedido, ou null se passar do máximo (para de ler assim que o ultrapassa).</summary>
    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, int maxBytes, CancellationToken ct)
    {
        if (request.ContentLength > maxBytes)
            return null;

        using var body = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, ct)) > 0)
        {
            if (body.Length + read > maxBytes)
                return null;
            body.Write(buffer, 0, read);
        }
        return body.ToArray();
    }

    private static IResult ToResult(AccountResult result, string field) =>
        result.Succeeded
            ? Results.Ok(result.Account)
            : Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [.. result.Errors] });

    internal static Guid? UserId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
