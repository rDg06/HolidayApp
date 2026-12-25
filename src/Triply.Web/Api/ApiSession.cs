using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Triply.Web.Api;

/// <summary>
/// O cookie de sessão do browser e o IP dele, para o servidor Blazor poder falar com a API em
/// nome do utilizador.
/// </summary>
/// <remarks>
/// <para>
/// No Interactive Auto, os componentes correm primeiro no servidor (Blazor Server) e só depois
/// no browser (WebAssembly). No browser, os pedidos a /api levam o cookie automaticamente. No
/// servidor, quem tem de o juntar ao pedido é este serviço.
/// </para>
/// <para>
/// Este serviço é "scoped". Num pedido HTTP normal (páginas estáticas, como o login), lê o
/// cookie do <see cref="HttpContext"/>. Num circuito do Blazor Server não há HttpContext fiável
/// depois do arranque, por isso o <see cref="SessionCircuitHandler"/> guarda o cookie quando o
/// circuito abre (o pedido de ligação do browser traz os cookies).
/// </para>
/// </remarks>
public sealed class ApiSession(IHttpContextAccessor accessor)
{
    /// <summary>
    /// Prefixo dos cookies da sessão (o Identity pode dividir um cookie grande em vários:
    /// "triply.session", "triply.sessionC1"…).
    /// </summary>
    public const string CookiePrefix = "triply.session";

    private bool _captured;
    private string? _cookieHeader;
    private string? _clientIp;

    /// <summary>O cabeçalho Cookie a enviar à API: só os cookies da sessão, nunca os outros.</summary>
    public string? CookieHeader
    {
        get
        {
            CaptureIfNeeded();
            return _cookieHeader;
        }
    }

    /// <summary>O IP do browser, para a API limitar as tentativas de login por pessoa e não pelo servidor Web.</summary>
    public string? ClientIp
    {
        get
        {
            CaptureIfNeeded();
            return _clientIp;
        }
    }

    /// <summary>Lê o cookie e o IP do pedido atual. O circuito chama-o quando abre.</summary>
    public void Capture()
    {
        if (accessor.HttpContext is not { } context)
            return;

        var cookies = context.Request.Cookies
            .Where(c => c.Key.StartsWith(CookiePrefix, StringComparison.Ordinal))
            .Select(c => $"{c.Key}={c.Value}")
            .ToList();
        _cookieHeader = cookies.Count > 0 ? string.Join("; ", cookies) : null;
        _clientIp = context.Connection.RemoteIpAddress?.ToString();
        _captured = true;
    }

    /// <summary>
    /// Num pedido HTTP, o contexto muda a cada pedido, por isso lê sempre. Num circuito, usa o
    /// que foi capturado quando abriu.
    /// </summary>
    private void CaptureIfNeeded()
    {
        if (!_captured || accessor.HttpContext is not null)
            Capture();
    }
}

/// <summary>Guarda o cookie de sessão quando um circuito do Blazor Server abre.</summary>
internal sealed class SessionCircuitHandler(ApiSession session) : CircuitHandler
{
    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        session.Capture();
        return Task.CompletedTask;
    }
}

/// <summary>Junta o cookie de sessão e o IP do browser a cada pedido que o servidor faz à API.</summary>
internal sealed class ApiSessionHandler(ApiSession session) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (session.CookieHeader is { } cookie)
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (session.ClientIp is { } ip)
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", ip);
        return base.SendAsync(request, cancellationToken);
    }
}
