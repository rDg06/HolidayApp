using Triply.Application;

namespace Triply.Application.Services;

/// <summary>O plano de cada viagem.</summary>
public interface IVacationPlanService
{
    /// <summary>As minhas viagens e aquelas a que me adicionaram, com o resumo do plano de cada uma.</summary>
    Task<IReadOnlyList<VacationSummaryDto>> GetVacationsAsync(CancellationToken ct = default);

    /// <summary>O plano (vazio, se ainda não houver), ou null se a viagem não existir ou não a puder ver.</summary>
    Task<VacationPlanDto?> GetPlanAsync(Guid tripId, CancellationToken ct = default);

    /// <summary>Valida (incluindo os dias, contra as datas da viagem) e guarda o plano.</summary>
    Task<SavePlanResult> SavePlanAsync(Guid tripId, VacationPlanDto plan, CancellationToken ct = default);
}

/// <summary>Result of saving a plan: not found, invalid or saved.</summary>
public sealed record SavePlanResult(VacationPlanDto? Plan, IDictionary<string, string[]>? Errors, bool Conflict = false, bool Denied = false)
{
    public static SavePlanResult NotFound { get; } = new(null, null);

    /// <summary>Added to the trip with "view only" (or it is public): cannot change it.</summary>
    public static SavePlanResult ViewOnly { get; } = new(null, null, Denied: true);

    /// <summary>Someone else saved this plan after it was opened.</summary>
    public static SavePlanResult Outdated { get; } = new(null, null, Conflict: true);
    public static SavePlanResult Invalid(IDictionary<string, string[]> errors) => new(null, errors);
    public static SavePlanResult Saved(VacationPlanDto plan) => new(plan, null);
}
