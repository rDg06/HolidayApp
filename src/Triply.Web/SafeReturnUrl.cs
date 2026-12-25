namespace Triply.Web;

/// <summary>Para onde voltar depois do login: só páginas do próprio Triply (nunca outro site).</summary>
public static class SafeReturnUrl
{
    public const string Default = "/feed";

    public static string From(string? url) =>
        url is { Length: > 0 } && url[0] == '/' && !url.StartsWith("//", StringComparison.Ordinal) && !url.StartsWith("/\\", StringComparison.Ordinal)
            && !url.StartsWith("/login", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("/register", StringComparison.OrdinalIgnoreCase)
            && url != "/"
            ? url
            : Default;
}
