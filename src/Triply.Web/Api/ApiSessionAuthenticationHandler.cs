using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Triply.Application;

namespace Triply.Web.Api;

/// <summary>
/// Autenticação do Triply.Web: pergunta à API quem é o dono do cookie de sessão
/// (GET /api/auth/session).
/// </summary>
/// <remarks>
/// O Triply.Web não tem acesso à base de dados nem às chaves que cifram o cookie. Quem valida a
/// sessão é sempre a API, incluindo o security stamp (uma sessão terminada noutro dispositivo
/// deixa logo de valer aqui). O custo é um pedido interno por cada página pedida ao servidor.
/// Os pedidos a /api e aos ficheiros estáticos não passam por aqui.
/// </remarks>
public sealed class ApiSessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ApiHttpClientFactory clients)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "TriplySession";
    public const string DisplayNameClaim = "display_name";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.Keys.Any(k => k.StartsWith(ApiSession.CookiePrefix, StringComparison.Ordinal)) || IsStaticOrApi(Request.Path))
            return AuthenticateResult.NoResult();

        try
        {
            using var http = clients.Create(Context.RequestServices.GetRequiredService<ApiSession>());
            using var response = await http.GetAsync("api/auth/session", Context.RequestAborted);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return AuthenticateResult.NoResult(); // cookie expirado ou sessão terminada

            response.EnsureSuccessStatusCode();
            var session = await response.Content.ReadFromJsonAsync<SessionDto>(Context.RequestAborted);
            if (session is null)
                return AuthenticateResult.NoResult();

            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, session.UserId.ToString()),
                new Claim(ClaimTypes.Name, session.Username),
                new Claim(ClaimTypes.Email, session.Email),
                new Claim(DisplayNameClaim, session.Name),
            ], SchemeName);
            return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Logger.LogWarning(ex, "A API não respondeu ao verificar a sessão.");
            return AuthenticateResult.Fail("A API não está disponível.");
        }
    }

    /// <summary>Sem sessão: vai para o login e volta depois à página pedida.</summary>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        var back = Request.PathBase + Request.Path + Request.QueryString;
        Response.Redirect($"/login?returnUrl={Uri.EscapeDataString(back)}");
        return Task.CompletedTask;
    }

    /// <summary>Os pedidos a /api vão para a API (que verifica a sessão), e os ficheiros estáticos são públicos.</summary>
    private static bool IsStaticOrApi(PathString path) =>
        path.StartsWithSegments("/api")
        || path.StartsWithSegments("/_framework")
        || path.StartsWithSegments("/_content")
        || (Path.HasExtension(path.Value)
            && !path.StartsWithSegments("/_blazor")
            && !path.StartsWithSegments("/profile")); // "/profile/ana.silva" não é um ficheiro: o nome pode ter pontos
}
