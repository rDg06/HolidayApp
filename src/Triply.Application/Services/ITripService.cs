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

    /// <summary>
    /// Põe ou troca a fotografia de capa. Podem fazê-lo o dono e quem pode editar. Numa viagem pública
    /// é preciso o email confirmado, como para publicar fotografias.
    /// </summary>
    /// <summary>Muda a paisagem do cartaz (null: automática). O dono e quem pode editar.</summary>
    Task<ServiceResult<TripDto>> SetLandscapeAsync(Guid id, Landscape? landscape, CancellationToken ct = default);

    Task<ServiceResult<TripDto>> SetCoverAsync(Guid id, byte[] file, CancellationToken ct = default);

    /// <summary>Tira a fotografia de capa. Se não houver nenhuma, não faz nada.</summary>
    Task<ServiceResult<TripDto>> RemoveCoverAsync(Guid id, CancellationToken ct = default);

    /// <summary>Se posso abrir este ficheiro: é a capa de uma viagem que posso ver.</summary>
    Task<bool> CanReadCoverAsync(string key, CancellationToken ct = default);

    /// <summary>Apaga uma viagem minha e tudo o que é dela. False se não existir ou não for minha.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken ct = default);
}
