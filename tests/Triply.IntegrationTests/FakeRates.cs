using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace Triply.IntegrationTests;

/// <summary>Faz de Frankfurter: nos testes nenhum pedido sai para a internet.</summary>
public sealed class FakeRates : HttpMessageHandler
{
    private readonly ConcurrentQueue<string> _requests = new();

    public bool Down { get; set; }

    /// <summary>Os pedidos feitos ("/v2/rates?…").</summary>
    public IReadOnlyList<string> Requests => [.. _requests];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        _requests.Enqueue(request.RequestUri!.PathAndQuery);
        if (Down)
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        // A 1 de maio um euro valia 1,25 dólares; nos outros dias, 1,10. Do metical não há taxa.
        var may = request.RequestUri.Query.Contains("date=2026-05-01");
        var json = $$"""
            [{"date":"{{(may ? "2026-05-01" : "2026-12-24")}}","base":"EUR","quote":"USD","rate":{{(may ? "1.25" : "1.1")}}},
             {"date":"2026-04-30","base":"EUR","quote":"IDR","rate":20000}]
            """;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }

    // O HttpClientFactory desfaz-se dos handlers; este dura o teste inteiro
    protected override void Dispose(bool disposing) { }
}
