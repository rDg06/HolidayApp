namespace Triply.Application.Services;

/// <summary>
/// As despesas e o orçamento de uma viagem. Gravam-se um a um, ao contrário do resto do plano. Cada
/// alteração devolve tudo atualizado, já com o que as outras pessoas mudaram.
/// </summary>
public interface ITripExpenseService
{
    /// <summary>Null se a viagem não existir ou não a puder ver.</summary>
    Task<TripExpensesDto?> GetAsync(Guid tripId, CancellationToken ct = default);

    Task<ServiceResult<TripExpensesDto>> AddAsync(Guid tripId, SaveExpenseRequest request, CancellationToken ct = default);
    Task<ServiceResult<TripExpensesDto>> UpdateAsync(Guid tripId, Guid expenseId, SaveExpenseRequest request, CancellationToken ct = default);
    Task<ServiceResult<TripExpensesDto>> DeleteAsync(Guid tripId, Guid expenseId, CancellationToken ct = default);

    /// <summary>
    /// Preenche a taxa de câmbio das despesas que não a têm, com a do dia de cada uma. As que o
    /// serviço não souber ficam como estão.
    /// </summary>
    Task<ServiceResult<TripExpensesDto>> FillRatesAsync(Guid tripId, CancellationToken ct = default);

    /// <summary>Regista dinheiro que uma pessoa deu a outra. A aplicação não move dinheiro.</summary>
    Task<ServiceResult<TripExpensesDto>> AddPaymentAsync(Guid tripId, SavePaymentRequest request, CancellationToken ct = default);
    Task<ServiceResult<TripExpensesDto>> DeletePaymentAsync(Guid tripId, Guid paymentId, CancellationToken ct = default);

    /// <summary>O orçamento de uma categoria. Sem valor nem notas, deixa de existir.</summary>
    Task<ServiceResult<TripExpensesDto>> SetBudgetAsync(Guid tripId, ExpenseCategory category, SaveBudgetRequest request, CancellationToken ct = default);
}
