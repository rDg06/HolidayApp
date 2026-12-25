namespace Triply.Web.Api;

/// <summary>
/// Passa para o browser os cookies que a API definiu numa resposta (iniciar ou terminar sessão).
/// As páginas de login e de registo correm no servidor e chamam a API. O cookie que a API devolve
/// tem de chegar ao browser na resposta da página.
/// </summary>
public static class SessionCookies
{
    public static void CopyToBrowser(HttpResponseMessage apiResponse, HttpResponse browserResponse)
    {
        if (!apiResponse.Headers.TryGetValues("Set-Cookie", out var cookies))
            return;

        foreach (var cookie in cookies)
            browserResponse.Headers.Append("Set-Cookie", cookie);
    }
}
