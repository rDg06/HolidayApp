using Triply.Application;

namespace Triply.Api.Endpoints;

public static class PlanEndpoints
{
    public static RouteGroupBuilder MapPlanEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/trips/{id:guid}/plan").WithTags("Plans");

        // GET /api/trips/{id}/plan
        group.MapGet("/", async (Guid id, IVacationPlanService service, CancellationToken ct) =>
        {
            var plan = await service.GetPlanAsync(id, ct);
            return plan is null ? Results.NotFound() : Results.Ok(plan);
        });

        // PUT /api/trips/{id}/plan
        group.MapPut("/", async (Guid id, VacationPlanDto plan, IVacationPlanService service, CancellationToken ct) =>
        {
            // As listas enviadas a null ficam vazias
            plan.Bookings ??= [];
            plan.Days ??= [];
            plan.Tasks ??= [];
            plan.Expenses ??= [];
            plan.Places ??= [];

            var result = await service.SavePlanAsync(id, plan, ct);
            return result switch
            {
                { Errors: { } errors } => Results.ValidationProblem(errors),
                { Denied: true } => Results.Problem(
                    title: "Só podes ver esta viagem. Pede a quem a criou que te deixe editar.",
                    statusCode: StatusCodes.Status403Forbidden),
                { Conflict: true } => Results.Problem(
                    title: "Outra pessoa guardou alterações a esta viagem depois de a abrires. "
                           + "Recarrega a página para veres a versão nova e faz as tuas alterações outra vez.",
                    statusCode: StatusCodes.Status409Conflict),
                { Plan: { } saved } => Results.Ok(saved),
                _ => Results.NotFound(),
            };
        });

        return api;
    }
}
