namespace Triply.Application.Services;

/// <summary>Taxas de câmbio de referência, vindas de um serviço externo.</summary>
public interface IExchangeRates
{
    /// <summary>
    /// Quanto vale uma unidade de <paramref name="from"/> em <paramref name="to"/>, no dia pedido ou no
    /// último com taxa antes dele. Sem dia, ou com um dia futuro, é a mais recente. Devolve null se não
    /// houver taxa ou se o serviço não responder: nesse caso, a taxa escreve-se à mão.
    /// </summary>
    Task<ExchangeRateDto?> GetAsync(string from, string to, DateOnly? date, CancellationToken ct = default);
}
