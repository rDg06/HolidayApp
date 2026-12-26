namespace Triply.Domain.Entities;

/// <summary>
/// O plano de uma viagem (um por viagem): reservas, locais, dias, tarefas e despesas, num documento
/// JSON. Estas partes passam a tabelas próprias ao longo da fase 4 e da fase 5.
/// </summary>
public sealed class VacationPlan
{
    /// <summary>A viagem a que pertence (também é a chave).</summary>
    public Guid TripId { get; set; }

    /// <summary>O dono da viagem.</summary>
    public Guid UserId { get; set; }

    /// <summary>JSON com o <c>VacationPlanDto</c>.</summary>
    public required string Content { get; set; }

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
