using Triply.Application;
using Triply.Application.Services;

namespace Triply.Api.Endpoints;

/// <summary>A taxa de câmbio de referência de um dia, para preencher uma despesa.</summary>
public static class ExchangeRateEndpoints
{
    public static RouteGroupBuilder MapExchangeRateEndpoints(this RouteGroupBuilder api)
    {
        // GET /api/exchange-rates?from=USD&to=EUR&date=2026-05-03 — 404 se não houver taxa ou o serviço não responder
        api.MapGet("/exchange-rates", async (string from, string to, DateOnly? date, IExchangeRates rates, CancellationToken ct) =>
        {
            if (!Currencies.IsValid(from) || !Currencies.IsValid(to) || from == to || date is { Year: < 2000 or > 2100 })
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Currency"] = ["Escolhe duas moedas diferentes da lista e um dia válido."] });

            return await rates.GetAsync(from, to, date, ct) is { } rate ? Results.Ok(rate) : Results.NotFound();
        }).WithTags("Expenses");

        return api;
    }
}
