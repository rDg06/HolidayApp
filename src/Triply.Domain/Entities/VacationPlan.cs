namespace Triply.Domain.Entities;

/// <summary>
/// O plano de uma viagem (um por viagem). As partes estão em tabelas próprias (dias, atividades,
/// alojamento, reservas e tarefas); aqui fica o que é do plano inteiro. Existe a partir da
/// primeira vez que se guarda.
/// </summary>
public sealed class VacationPlan
{
    /// <summary>A viagem a que pertence (também é a chave).</summary>
    public Guid TripId { get; set; }

    /// <summary>O dono da viagem.</summary>
    public Guid UserId { get; set; }

    /// <summary>Como se vai de um local para o outro, no mapa.</summary>
    public RouteMode RouteMode { get; set; }

    /// <summary>Quando foi guardado pela última vez: é daqui que sai a versão.</summary>
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
