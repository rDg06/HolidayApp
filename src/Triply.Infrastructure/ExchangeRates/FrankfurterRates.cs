using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Triply.Application.Validation;

namespace Triply.Infrastructure.ExchangeRates;

/// <summary>
/// Taxas do Frankfurter (frankfurter.dev). Pede de uma vez as de todas as moedas da app num dia, em
/// relação ao euro, e guarda-as em memória. O serviço só recebe códigos de moeda e datas.
/// </summary>
internal sealed class FrankfurterRates(
    IHttpClientFactory clients, IMemoryCache cache, TimeProvider clock, IOptions<ExchangeRateOptions> options, ILogger<FrankfurterRates> logger)
    : IExchangeRates, IDisposable
{
    public const string ClientName = "frankfurter";

    private const string Euro = "EUR";
    private const string PausedKey = "exchange-rates:paused";
    private static readonly string Quotes = string.Join(',', Currencies.All.Select(c => c.Code).Where(c => c != Euro));

    /// <summary>Poucos pedidos ao mesmo tempo, para não abusar de um serviço gratuito.</summary>
    private readonly SemaphoreSlim _gate = new(4);

    public async Task<ExchangeRateDto?> GetAsync(string from, string to, DateOnly? date, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var rates = await PerEuroAsync(date < today ? date : null, ct);
        if (rates is null || Find(rates, from) is not { } a || Find(rates, to) is not { } b)
            return null;

        var rate = Round(b.Rate / a.Rate);
        return rate is > 0 and <= ExpenseValidator.MaxRate ? new(rate, a.Date < b.Date ? a.Date : b.Date) : null;

        // O euro vale sempre 1; o dia é o da outra moeda
        static DayRate? Find(Dictionary<string, DayRate> rates, string code) =>
            code == Euro ? new(Euro, 1, DateOnly.MaxValue) : rates.GetValueOrDefault(code);
    }

    /// <summary>Seis algarismos significativos, sem passar das casas decimais que a base de dados guarda.</summary>
    internal static decimal Round(decimal rate)
    {
        var decimals = 6;
        for (var x = rate; x >= 1 && decimals > 0; x /= 10)
            decimals--;
        for (var x = rate; x is > 0 and < 0.1m && decimals < ExpenseValidator.RateDecimals; x *= 10)
            decimals++;
        return Math.Round(rate, decimals, MidpointRounding.AwayFromZero);
    }

    private async Task<Dictionary<string, DayRate>?> PerEuroAsync(DateOnly? date, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.Value.BaseUrl))
            return null;

        var key = $"exchange-rates:{date:yyyy-MM-dd}";
        if (cache.TryGetValue(key, out Dictionary<string, DayRate>? known))
            return known;

        await _gate.WaitAsync(ct);
        try
        {
            // Outro pedido pode ter trazido as taxas, ou visto que o serviço está em baixo
            if (cache.TryGetValue(key, out known))
                return known;
            if (cache.TryGetValue(PausedKey, out _))
                return null;

            var rates = await FetchAsync(date, ct);
            cache.Set(key, rates, date is null ? TimeSpan.FromHours(1) : TimeSpan.FromDays(1));
            return rates;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            // Durante um minuto não se insiste: quem está a escrever uma despesa não fica à espera
            logger.LogWarning(ex, "Não foi possível obter as taxas de câmbio.");
            cache.Set(PausedKey, true, TimeSpan.FromMinutes(1));
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Dictionary<string, DayRate>> FetchAsync(DateOnly? date, CancellationToken ct)
    {
        var url = $"v2/rates?base={Euro}&quotes={Quotes}{(date is { } day ? $"&date={day:yyyy-MM-dd}" : "")}";
        using var response = await clients.CreateClient(ClientName).GetAsync(url, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return []; // não há taxas para esse dia

        response.EnsureSuccessStatusCode();
        var rows = await response.Content.ReadFromJsonAsync<List<DayRate>>(ct) ?? [];
        return rows.Where(r => r is { Rate: > 0, Quote: not null }).DistinctBy(r => r.Quote).ToDictionary(r => r.Quote);
    }

    public void Dispose() => _gate.Dispose();

    /// <summary>Quanto vale um euro numa moeda, e o dia dessa taxa.</summary>
    private sealed record DayRate(string Quote, decimal Rate, DateOnly Date);
}
