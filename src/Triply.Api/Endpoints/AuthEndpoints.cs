using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Triply.Api.Identity;
using Triply.Application.Validation;
using Triply.Infrastructure.Identity;

namespace Triply.Api.Endpoints;

/// <summary>
/// Sessão: criar conta, iniciar e terminar sessão e saber quem tem a sessão iniciada.
/// São os únicos endpoints que funcionam sem sessão.
/// </summary>
/// <remarks>
/// Proteção contra CSRF: os pedidos com corpo exigem JSON (um formulário de outro site não
/// consegue enviar JSON sem um preflight de CORS, que a API não autoriza), e o cookie é
/// SameSite=Lax, por isso não vai nos POSTs feitos a partir de outros sites.
/// </remarks>
public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/auth").WithTags("Autenticação").AllowAnonymous();

        // POST /api/auth/register — cria a conta e inicia sessão
        group.MapPost("/register", async (RegisterRequest request, IConfiguration configuration, IAccountService accounts,
            IAccountEmailService emails, UserManager<AppUser> users, SignInManager<AppUser> signIn, CancellationToken ct) =>
        {
            if (InviteCode(configuration) is { } code && !Matches(request.InviteCode ?? "", code))
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ct); // atrasa quem tenta adivinhar
                return Errors("O código de convite está errado. Pede-o a quem te convidou.");
            }

            var result = await accounts.RegisterAsync(request, ct);
            if (!result.Succeeded || await users.FindByIdAsync(result.UserId!.Value.ToString()) is not { } user)
                return Errors(result.Errors);

            await emails.SendConfirmationAsync(user.Id, ct);
            await signIn.SignInAsync(user, isPersistent: true);
            return Results.Ok(ToSession(user));
        })
        .RequireRateLimiting(AuthenticationSetup.RateLimitPolicy);

        // POST /api/auth/login — com email ou nome de utilizador
        group.MapPost("/login", async (LoginRequest request, UserManager<AppUser> users, SignInManager<AppUser> signIn, CancellationToken ct) =>
        {
            var login = (request.Login ?? "").Trim();
            var user = login.Contains('@') && !login.StartsWith('@')
                ? await users.FindByEmailAsync(AccountValidator.NormaliseEmail(login))
                : await users.FindByNameAsync(AccountValidator.NormaliseUsername(login));

            if (user is null)
            {
                // Demora o mesmo que uma password errada: não revela que emails têm conta
                users.PasswordHasher.HashPassword(new AppUser(), request.Password ?? "");
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
                return WrongCredentials();
            }

            var result = await signIn.PasswordSignInAsync(user, request.Password ?? "", request.RememberMe, lockoutOnFailure: true);
            if (result.Succeeded)
                return Results.Ok(ToSession(user));

            if (result.IsLockedOut)
                return Errors("Demasiadas tentativas erradas. A conta fica bloqueada durante 15 minutos.");

            await Task.Delay(TimeSpan.FromSeconds(1), ct);
            return WrongCredentials();
        })
        .RequireRateLimiting(AuthenticationSetup.RateLimitPolicy);

        // POST /api/auth/logout — termina a sessão neste dispositivo
        group.MapPost("/logout", async (SignInManager<AppUser> signIn) =>
        {
            await signIn.SignOutAsync();
            return Results.NoContent();
        });

        // POST /api/auth/forgot-password — a resposta é sempre igual: não revela que emails têm conta
        group.MapPost("/forgot-password", async (ForgotPasswordRequest request, IAccountEmailService emails, CancellationToken ct) =>
            await emails.SendPasswordResetAsync(request.Email, ct)
                ? Results.NoContent()
                : Errors("Este servidor ainda não envia emails. Pede ajuda a quem gere o Triply."))
        .RequireRateLimiting(AuthenticationSetup.RateLimitPolicy);

        // POST /api/auth/reset-password — com o código do email
        group.MapPost("/reset-password", async (ResetPasswordRequest request, IAccountEmailService emails, CancellationToken ct) =>
            ToResult(await emails.ResetPasswordAsync(request.UserId, request.Token, request.Password, ct)))
        .RequireRateLimiting(AuthenticationSetup.RateLimitPolicy);

        // POST /api/auth/confirm-email — com o código do email
        group.MapPost("/confirm-email", async (ConfirmEmailRequest request, IAccountEmailService emails, CancellationToken ct) =>
            ToResult(await emails.ConfirmAsync(request.UserId, request.Token, ct)))
        .RequireRateLimiting(AuthenticationSetup.RateLimitPolicy);

        // POST /api/auth/confirm-email-change — passa a usar o email novo, com o código do email
        group.MapPost("/confirm-email-change", async (ConfirmEmailRequest request, IAccountEmailService emails, CancellationToken ct) =>
            ToResult(await emails.ConfirmEmailChangeAsync(request.UserId, request.Token, ct)))
        .RequireRateLimiting(AuthenticationSetup.RateLimitPolicy);

        // GET /api/auth/registration — se o registo pede código de convite (para a página de registo)
        group.MapGet("/registration", (IConfiguration configuration) =>
            Results.Ok(new RegistrationOptionsDto(InviteCode(configuration) is not null)));

        // GET /api/auth/session — quem tem a sessão iniciada (401 sem sessão)
        group.MapGet("/session", async (ClaimsPrincipal principal, UserManager<AppUser> users) =>
            principal.Identity?.IsAuthenticated == true && await users.GetUserAsync(principal) is { } user
                ? Results.Ok(ToSession(user))
                : Results.Unauthorized());

        return api;
    }

    /// <summary>
    /// Código de convite ("Auth:InviteCode"). Enquanto estiver definido, só cria conta quem o
    /// tiver (beta fechada). Vazio: o registo é aberto a toda a gente.
    /// </summary>
    public static string? InviteCode(IConfiguration configuration) =>
        configuration["Auth:InviteCode"] is { Length: > 0 } code ? code : null;

    private static SessionDto ToSession(AppUser user) =>
        new(user.Id, user.UserName ?? "", user.DisplayName, user.Email ?? "");

    private static IResult WrongCredentials() => Errors("O email, o nome de utilizador ou a password estão errados.");

    private static IResult ToResult(IReadOnlyList<string> errors) =>
        errors.Count == 0 ? Results.NoContent() : Errors(errors);

    private static IResult Errors(params IEnumerable<string> errors) =>
        Results.BadRequest(new AuthErrorDto([.. errors]));

    /// <summary>Compara em tempo constante (o código não se adivinha pelo tempo de resposta).</summary>
    private static bool Matches(string attempt, string expected) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(attempt)),
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
}
