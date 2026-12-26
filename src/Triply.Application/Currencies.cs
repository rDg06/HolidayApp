namespace Triply.Application;

/// <summary>Uma moeda: código ISO 4217, nome e símbolo.</summary>
public sealed record Currency(string Code, string Name, string Symbol);

/// <summary>As moedas que uma viagem pode ter: primeiro o euro, depois por ordem alfabética.</summary>
public static class Currencies
{
    public const string Default = "EUR";

    // Símbolos ambíguos ("$", "kr", "£" de vários países) ficam com o código, para não enganar
    public static IReadOnlyList<Currency> All { get; } =
    [
        new("EUR", "Euro", "€"),
        new("THB", "Baht tailandês", "THB"),
        new("CZK", "Coroa checa", "CZK"),
        new("DKK", "Coroa dinamarquesa", "DKK"),
        new("ISK", "Coroa islandesa", "ISK"),
        new("NOK", "Coroa norueguesa", "NOK"),
        new("SEK", "Coroa sueca", "SEK"),
        new("AED", "Dirham dos Emirados", "AED"),
        new("MAD", "Dirham marroquino", "MAD"),
        new("AUD", "Dólar australiano", "AUD"),
        new("CAD", "Dólar canadiano", "CAD"),
        new("USD", "Dólar dos Estados Unidos", "US$"),
        new("NZD", "Dólar neozelandês", "NZD"),
        new("CVE", "Escudo cabo-verdiano", "CVE"),
        new("HUF", "Florim húngaro", "HUF"),
        new("CHF", "Franco suíço", "CHF"),
        new("JPY", "Iene", "JPY"),
        new("AOA", "Kwanza", "AOA"),
        new("RON", "Leu romeno", "RON"),
        new("GBP", "Libra esterlina", "£"),
        new("EGP", "Libra egípcia", "EGP"),
        new("TRY", "Lira turca", "TRY"),
        new("MZN", "Metical", "MZN"),
        new("MXN", "Peso mexicano", "MXN"),
        new("ZAR", "Rand", "ZAR"),
        new("BRL", "Real", "R$"),
        new("IDR", "Rupia indonésia", "IDR"),
        new("INR", "Rupia indiana", "INR"),
        new("CNY", "Yuan", "CNY"),
        new("PLN", "Zlóti", "PLN"),
    ];

    public static bool IsValid(string? code) => All.Any(c => c.Code == code);

    /// <summary>O símbolo, ou o próprio código se a moeda não estiver na lista.</summary>
    public static string SymbolOf(string? code) => All.FirstOrDefault(c => c.Code == code)?.Symbol ?? code ?? "";
}
