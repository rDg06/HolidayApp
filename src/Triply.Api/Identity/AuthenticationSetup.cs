using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Triply.Api.Endpoints;
using Triply.Domain.Abstractions;

namespace Triply.Api.Identity;

/// <summary>
/// Autenticação da API: o cookie de sessão do ASP.NET Core Identity, o limite de tentativas de
/// login e a autorização.
/// </summary>
/// <remarks>
/// <para>
/// O browser nunca fala diretamente com a API. Fala com o Triply.Web, que reencaminha /api para
/// aqui (padrão BFF). Por isso o cookie fica no domínio da aplicação e é HttpOnly: o JavaScript
/// não lhe chega e não há tokens em localStorage.
/// </para>
/// <para>
/// Para clientes externos no futuro (por exemplo, apps móveis), basta acrescentar bearer tokens
/// (<c>AddBearerToken</c>) a este esquema sem mexer nos endpoints.
/// </para>
/// </remarks>
public static class AuthenticationSetup
{
    public const string CookieName = "triply.session";
    public const string RateLimitPolicy = "auth";
    public const string UploadPolicy = "uploads";

    public static IServiceCollection AddTriplyAuthentication(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();

        services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddIdentityCookies();

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = CookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromDays(30);
            options.SlidingExpiration = true;

            // É uma API: sem sessão responde 401 (e 403 sem permissão), nunca redireciona para páginas
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });

        // Mudar a password muda o security stamp. As sessões abertas com o stamp antigo (noutros
        // dispositivos) terminam na verificação seguinte. Com um intervalo curto, terminam quase logo.
        services.Configure<SecurityStampValidatorOptions>(options =>
            options.ValidationInterval = configuration.GetValue("Auth:SessionCheckInterval", TimeSpan.FromMinutes(1)));

        services.AddAuthorization();

        // Login e registo: no máximo 10 tentativas por minuto de cada endereço IP (contra adivinhar
        // passwords). O bloqueio da conta do Identity (5 tentativas erradas) protege cada conta.
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, ct) =>
                await Results.Problem(title: "Demasiadas tentativas. Espera um minuto e tenta outra vez.",
                    statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(context.HttpContext);
            options.AddPolicy(RateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = configuration.GetValue("Auth:AttemptsPerMinute", 10),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }));

            // Enviar ficheiros: por conta, porque tratar imagens gasta processador e disco
            options.AddPolicy(UploadPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    AccountEndpoints.UserId(context.User)?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = configuration.GetValue("Storage:UploadsPerMinute", 40),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }));
        });

        // O IP real do browser vem no X-Forwarded-For que o Triply.Web acrescenta. Só se aceita
        // um salto: a API tem de estar numa rede privada, acessível apenas pelo Triply.Web.
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        return services;
    }
}
