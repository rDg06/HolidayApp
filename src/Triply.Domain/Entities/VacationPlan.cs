namespace Triply.Domain.Entities;

/// <summary>
/// O plano de uma viagem (um por viagem): a parte que ainda está num documento
/// JSON, ou seja, as tarefas e a forma de deslocação. O resto está em tabelas próprias.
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
