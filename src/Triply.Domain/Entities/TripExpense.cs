namespace Triply.Domain.Entities;

/// <summary>Dinheiro gasto numa viagem. Guarda sempre o valor e a moeda originais.</summary>
public sealed class TripExpense
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TripId { get; set; }

    /// <summary>Quem a registou. Sem valor se a conta já não existir, ou se veio dos planos antigos.</summary>
    public Guid? CreatedById { get; set; }

    /// <summary>Quem a pagou. Continua cá se a pessoa sair da viagem; fica sem valor se apagar a conta.</summary>
    public Guid? PaidById { get; set; }

    public ExpenseCategory Category { get; set; }
    public string? Description { get; set; }

    public decimal Amount { get; set; }

    /// <summary>Código ISO 4217 da moeda em que se pagou.</summary>
    public required string Currency { get; set; }

    /// <summary>
    /// Quanto vale uma unidade de <see cref="Currency"/> na moeda da viagem. Só conta se as moedas forem
    /// diferentes; sem taxa, a despesa não entra nos totais.
    /// </summary>
    public decimal? Rate { get; set; }

    public DateOnly? Date { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>O valor na moeda da viagem, ou null se faltar a taxa.</summary>
    public decimal? AmountIn(string tripCurrency) =>
        Currency == tripCurrency ? Amount : Rate is { } rate ? Math.Round(Amount * rate, 2, MidpointRounding.AwayFromZero) : null;
}
