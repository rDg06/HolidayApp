namespace Triply.Api.Endpoints;

/// <summary>Transforma o resultado de um serviço na resposta HTTP.</summary>
internal static class ServiceResults
{
    /// <param name="field">O campo a que se refere o erro de validação.</param>
    public static IResult ToHttp<T>(this ServiceResult<T> result, string field) where T : class => result.Status switch
    {
        SharingStatus.Ok => Results.Ok(result.Value),
        SharingStatus.Forbidden => Results.Problem(title: result.Error, statusCode: StatusCodes.Status403Forbidden),
        SharingStatus.Conflict => Results.Problem(title: result.Error, statusCode: StatusCodes.Status409Conflict),
        SharingStatus.Invalid => Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [result.Error ?? "Pedido inválido."] }),
        _ => Results.NotFound(),
    };
}
