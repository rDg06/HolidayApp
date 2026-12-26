namespace Triply.Infrastructure.ExchangeRates;

/// <summary>Configuração das taxas de câmbio ("ExchangeRates").</summary>
public sealed class ExchangeRateOptions
{
    public const string Section = "ExchangeRates";

    /// <summary>O endereço do Frankfurter: o público ou um alojado por nós. Vazio desliga as taxas automáticas.</summary>
    public string BaseUrl { get; set; } = "https://api.frankfurter.dev/";

    public bool IsValid => string.IsNullOrWhiteSpace(BaseUrl) || Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
}
