namespace Triply.Application.Services;

/// <summary>Os dados de cada viagem. O plano está em <see cref="IVacationPlanService"/>.</summary>
public interface ITripService
{
    /// <summary>A viagem, ou null se não existir ou se eu não a puder ver.</summary>
    Task<TripDto?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Cria uma viagem minha, privada. O pedido já vem validado.</summary>
    Task<TripDto> CreateAsync(SaveTripRequest request, CancellationToken ct = default);

    /// <summary>
    /// Muda os dados da viagem. Quem foi adicionado com "pode editar" não muda o título nem as datas:
    /// contam no calendário e nos dias de férias do dono.
    /// </summary>
    Task<ServiceResult<TripDto>> UpdateAsync(Guid id, SaveTripRequest request, CancellationToken ct = default);

    /// <summary>Apaga uma viagem minha e tudo o que é dela. False se não existir ou não for minha.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken ct = default);
}
