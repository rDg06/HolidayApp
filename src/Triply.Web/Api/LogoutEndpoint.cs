namespace Triply.Web.Api;

public static class LogoutEndpoint
{
    /// <summary>
    /// POST /logout: termina a sessão na API e apaga o cookie no browser.
    /// </summary>
    /// <remarks>
    /// É um formulário simples (POST). Um link ou uma imagem noutro site (GET) não consegue
    /// terminar a sessão. Também se recusam POSTs vindos de outros sites (Sec-Fetch-Site/Origin),
    /// porque o formulário corre em componentes interativos que podem não ter token antiforgery.
    /// </remarks>
    public static void MapLogout(this IEndpointRouteBuilder app) =>
        app.MapPost("/logout", async (HttpContext context, ApiHttpClientFactory clients, ApiSession session) =>
        {
            if (!IsSameOrigin(context.Request))
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            using var http = clients.Create(session);
            try
            {
                using var response = await http.PostAsync("api/auth/logout", null, context.RequestAborted);
                SessionCookies.CopyToBrowser(response, context.Response);
            }
            catch (HttpRequestException)
            {
                // Sem API: o cookie é apagado na mesma, mais abaixo
            }

            foreach (var name in context.Request.Cookies.Keys.Where(k => k.StartsWith(ApiSession.CookiePrefix, StringComparison.Ordinal)))
                context.Response.Cookies.Delete(name);

            return Results.Redirect("/");
        })
        .DisableAntiforgery();

    private static bool IsSameOrigin(HttpRequest request)
    {
        var site = request.Headers["Sec-Fetch-Site"].ToString();
        if (site.Length > 0)
            return site is "same-origin" or "none";

        // Browsers antigos: comparar a origem com este servidor
        var origin = request.Headers.Origin.ToString();
        return origin.Length == 0
            || (Uri.TryCreate(origin, UriKind.Absolute, out var uri) && string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase));
    }
}
