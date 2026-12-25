using Microsoft.AspNetCore.Components.Server.Circuits;
using Triply.Web.Client.Services;

namespace Triply.Web.Api;

/// <summary>Cria os HttpClient que o servidor Web usa para falar com a API, com a sessão do utilizador.</summary>
public sealed class ApiHttpClientFactory(Uri baseAddress, SocketsHttpHandler sockets)
{
    /// <summary>
    /// Um HttpClient barato: as ligações TCP são partilhadas pelo <see cref="SocketsHttpHandler"/>
    /// e não são fechadas quando o cliente é descartado.
    /// </summary>
    public HttpClient Create(ApiSession session) =>
        new(new ApiSessionHandler(session) { InnerHandler = sockets }, disposeHandler: false) { BaseAddress = baseAddress };
}

public static class ApiServices
{
    /// <summary>
    /// Regista o acesso à API: a sessão, o HttpClient e o <see cref="ICalendarApi"/> que os
    /// componentes usam quando correm no servidor. No browser (WebAssembly), o mesmo
    /// <see cref="ICalendarApi"/> fala com /api deste servidor, que o reencaminha para a API.
    /// </summary>
    public static IServiceCollection AddTriplyApi(this IServiceCollection services, Uri apiBaseUrl)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton(new SocketsHttpHandler
        {
            // O servidor junta os cookies à mão (só os da sessão) e não segue redirecionamentos
            UseCookies = false,
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        });
        services.AddSingleton(sp => new ApiHttpClientFactory(apiBaseUrl, sp.GetRequiredService<SocketsHttpHandler>()));

        services.AddScoped<ApiSession>();
        services.AddScoped<CircuitHandler, SessionCircuitHandler>();
        services.AddScoped(sp => sp.GetRequiredService<ApiHttpClientFactory>().Create(sp.GetRequiredService<ApiSession>()));
        services.AddScoped<ICalendarApi, CalendarApi>();

        return services;
    }
}
