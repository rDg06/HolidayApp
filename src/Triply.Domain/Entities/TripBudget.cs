namespace Triply.Domain.Entities;

/// <summary>Quanto se conta gastar numa categoria, na moeda da viagem. Há no máximo uma linha por categoria.</summary>
public sealed class TripBudget
{
    public Guid TripId { get; set; }
    public ExpenseCategory Category { get; set; }
    public decimal Amount { get; set; }

    /// <summary>De que é feito o valor ("seguro 50; lembranças 30").</summary>
    public string? Notes { get; set; }
}
