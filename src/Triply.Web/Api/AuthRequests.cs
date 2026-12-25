using System.Net;
using System.Text.Json;
using Triply.Application;

namespace Triply.Web.Api;

/// <summary>Pedidos de autenticação que só respondem "feito" ou uma lista de erros a mostrar.</summary>
public static class AuthRequests
{
    /// <summary>Os erros a mostrar, ou nenhum se correu bem.</summary>
    public static async Task<IReadOnlyList<string>> PostAsync<TRequest>(HttpClient api, string url, TRequest request)
    {
        try
        {
            using var response = await api.PostAsJsonAsync(url, request);
            if (response.IsSuccessStatusCode)
                return [];
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return ["Demasiadas tentativas. Espera um minuto e tenta outra vez."];

            var errors = (await response.Content.ReadFromJsonAsync<AuthErrorDto>())?.Errors;
            return errors is { Count: > 0 } ? errors : ["Não foi possível fazer o pedido. Tenta outra vez."];
        }
        catch (JsonException)
        {
            return ["Não foi possível fazer o pedido. Tenta outra vez."];
        }
        catch (HttpRequestException)
        {
            return ["O Triply não está disponível de momento. Tenta daqui a pouco."];
        }
    }
}
