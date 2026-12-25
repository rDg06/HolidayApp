namespace Triply.Infrastructure.Email;

/// <summary>Configuração do envio de emails (secção "Email").</summary>
public sealed class EmailOptions
{
    public const string Section = "Email";

    /// <summary>Servidor SMTP. Vazio: o envio está desligado e a confirmação de email não é exigida.</summary>
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string? Username { get; set; }

    /// <summary>Segredo: em produção vem da variável de ambiente <c>Email__Password</c>.</summary>
    public string? Password { get; set; }

    /// <summary>Exige ligação cifrada (TLS). Só se desliga em desenvolvimento, com a caixa de correio local.</summary>
    public bool RequireTls { get; set; } = true;

    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "Triply";

    /// <summary>
    /// Endereço público do Triply.Web, usado nos links dos emails. Vem da configuração e nunca do
    /// pedido: um cabeçalho Host falsificado faria o link apontar para outro site.
    /// </summary>
    public string PublicUrl { get; set; } = "";

    public bool Enabled => !string.IsNullOrWhiteSpace(Host);

    /// <summary>Com o envio ligado, o remetente e um endereço público válido são obrigatórios.</summary>
    public bool IsValid => !Enabled
        || (!string.IsNullOrWhiteSpace(FromAddress)
            && Uri.TryCreate(PublicUrl, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp));
}
