namespace Triply.Application.Services;

/// <summary>Um email pronto a enviar, em texto simples e em HTML.</summary>
public sealed record EmailMessage(string To, string Subject, string Text, string Html);

/// <summary>Envia emails. A implementação atual usa SMTP, que todos os fornecedores suportam.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}
