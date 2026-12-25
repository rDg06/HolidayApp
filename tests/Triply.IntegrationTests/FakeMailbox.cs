using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Triply.Application.Services;

namespace Triply.IntegrationTests;

/// <summary>Guarda os emails em vez de os enviar, e tira deles os links.</summary>
public sealed partial class FakeMailbox : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    /// <summary>Quantos envios falham antes de o "servidor" voltar a funcionar.</summary>
    public int Failures;

    public IReadOnlyList<EmailMessage> Sent => [.. _sent];

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (Interlocked.Decrement(ref Failures) >= 0)
            throw new IOException("Servidor de email em baixo.");
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    /// <summary>Espera pelo email com este assunto (o envio é feito em segundo plano).</summary>
    public async Task<EmailMessage> WaitForAsync(string to, string subject)
    {
        for (var i = 0; i < 100; i++)
        {
            if (_sent.LastOrDefault(m => m.To == to && m.Subject.Contains(subject)) is { } message)
                return message;
            await Task.Delay(100);
        }

        throw new TimeoutException($"Não chegou nenhum email \"{subject}\" para {to}.");
    }

    /// <summary>A conta e o código do link do email.</summary>
    public static (Guid User, string Token) Link(EmailMessage message)
    {
        var match = LinkPattern().Match(message.Text);
        return (Guid.Parse(match.Groups["user"].Value), WebUtility.UrlDecode(match.Groups["token"].Value));
    }

    [GeneratedRegex(@"\?user=(?<user>[0-9a-f-]+)&token=(?<token>\S+)")]
    private static partial Regex LinkPattern();
}
