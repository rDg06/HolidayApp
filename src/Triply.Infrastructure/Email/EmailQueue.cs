using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Triply.Infrastructure.Email;

/// <summary>
/// Fila de emails em memória. O pedido responde logo, sem esperar pelo servidor de email. Isto
/// também evita que o tempo de resposta revele que emails têm conta.
/// </summary>
/// <remarks>
/// Os emails por enviar perdem-se se a API reiniciar, e a pessoa pede outro. Uma fila persistente
/// só se justifica quando houver emails que não se possam repetir.
/// </remarks>
public sealed class EmailQueue(ILogger<EmailQueue> logger)
{
    private readonly Channel<EmailMessage> _channel = Channel.CreateBounded<EmailMessage>(
        new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    public void Enqueue(EmailMessage message)
    {
        if (!_channel.Writer.TryWrite(message))
            logger.LogError("A fila de emails está cheia: o email \"{Subject}\" não foi enviado.", message.Subject);
    }

    public IAsyncEnumerable<EmailMessage> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

/// <summary>Envia os emails da fila, um de cada vez, e volta a tentar quando o servidor falha.</summary>
internal sealed class EmailWorker(EmailQueue queue, IServiceScopeFactory scopes, ILogger<EmailWorker> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(15)];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in queue.ReadAllAsync(stoppingToken))
            await SendAsync(message, stoppingToken);
    }

    private async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(message, ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Sem o destinatário nem o conteúdo: o link do email é um segredo
                if (attempt >= RetryDelays.Length)
                {
                    logger.LogError(ex, "Não foi possível enviar o email \"{Subject}\".", message.Subject);
                    return;
                }

                logger.LogWarning(ex, "O envio do email \"{Subject}\" falhou. Nova tentativa a seguir.", message.Subject);
                await Task.Delay(RetryDelays[attempt], ct);
            }
        }
    }
}
