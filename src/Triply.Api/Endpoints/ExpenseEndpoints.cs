using Triply.Application;
using Triply.Application.Services;
using Triply.Application.Validation;

namespace Triply.Api.Endpoints;

/// <summary>As despesas e o orçamento de uma viagem. Todas as alterações devolvem a lista atualizada.</summary>
public static class ExpenseEndpoints
{
    public static RouteGroupBuilder MapExpenseEndpoints(this RouteGroupBuilder api)
    {
        var expenses = api.MapGroup("/trips/{id:guid}/expenses").WithTags("Expenses");

        // GET /api/trips/{id}/expenses
        expenses.MapGet("/", async (Guid id, ITripExpenseService service, CancellationToken ct) =>
            await service.GetAsync(id, ct) is { } found ? Results.Ok(found) : Results.NotFound());

        // POST /api/trips/{id}/expenses — o dono e quem pode editar
        expenses.MapPost("/", async (Guid id, SaveExpenseRequest request, ITripExpenseService service, CancellationToken ct) =>
        {
            var errors = ExpenseValidator.Validate(request);
            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            var result = await service.AddAsync(id, request, ct);
            return result.Value is { } added ? Results.Created($"/api/trips/{id}/expenses", added) : result.ToHttp("Expense");
        });

        // POST /api/trips/{id}/expenses/fill-rates — preenche as taxas de câmbio em falta
        expenses.MapPost("/fill-rates", async (Guid id, ITripExpenseService service, CancellationToken ct) =>
            (await service.FillRatesAsync(id, ct)).ToHttp("Expense"));

        // PUT /api/trips/{id}/expenses/{expenseId}
        expenses.MapPut("/{expenseId:guid}", async (Guid id, Guid expenseId, SaveExpenseRequest request, ITripExpenseService service, CancellationToken ct) =>
        {
            var errors = ExpenseValidator.Validate(request);
            return errors.Count > 0 ? Results.ValidationProblem(errors) : (await service.UpdateAsync(id, expenseId, request, ct)).ToHttp("Expense");
        });

        // DELETE /api/trips/{id}/expenses/{expenseId}
        expenses.MapDelete("/{expenseId:guid}", async (Guid id, Guid expenseId, ITripExpenseService service, CancellationToken ct) =>
            (await service.DeleteAsync(id, expenseId, ct)).ToHttp("Expense"));

        // POST /api/trips/{id}/payments — regista um acerto de contas entre duas pessoas
        api.MapPost("/trips/{id:guid}/payments", async (Guid id, SavePaymentRequest request, ITripExpenseService service, CancellationToken ct) =>
        {
            var errors = ExpenseValidator.Validate(request);
            return errors.Count > 0 ? Results.ValidationProblem(errors) : (await service.AddPaymentAsync(id, request, ct)).ToHttp("Payment");
        }).WithTags("Expenses");

        // DELETE /api/trips/{id}/payments/{paymentId}
        api.MapDelete("/trips/{id:guid}/payments/{paymentId:guid}", async (Guid id, Guid paymentId, ITripExpenseService service, CancellationToken ct) =>
            (await service.DeletePaymentAsync(id, paymentId, ct)).ToHttp("Payment")).WithTags("Expenses");

        // PUT /api/trips/{id}/budget/{category} — quanto se conta gastar numa categoria
        api.MapPut("/trips/{id:guid}/budget/{category}", async (Guid id, ExpenseCategory category, SaveBudgetRequest request, ITripExpenseService service, CancellationToken ct) =>
        {
            var errors = ExpenseValidator.Validate(category, request);
            return errors.Count > 0 ? Results.ValidationProblem(errors) : (await service.SetBudgetAsync(id, category, request, ct)).ToHttp("Budget");
        }).WithTags("Expenses");

        return api;
    }
}
