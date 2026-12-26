using Triply.Api.Identity;
using Triply.Application;
using Triply.Application.Validation;

namespace Triply.Api.Endpoints;

/// <summary>As viagens. O plano, a partilha e os gostos têm os seus endpoints em <c>/api/trips/{id}/…</c>.</summary>
public static class TripEndpoints
{
    public static RouteGroupBuilder MapTripEndpoints(this RouteGroupBuilder api)
    {
        var trips = api.MapGroup("/trips").WithTags("Trips");

        // GET /api/trips — as minhas e aquelas a que me adicionaram, com o resumo do plano
        trips.MapGet("/", async (IVacationPlanService service, CancellationToken ct) =>
            Results.Ok(await service.GetVacationsAsync(ct)));

        // GET /api/trips/{id}
        trips.MapGet("/{id:guid}", async (Guid id, ITripService service, CancellationToken ct) =>
            await service.GetAsync(id, ct) is { } trip ? Results.Ok(trip) : Results.NotFound());

        // POST /api/trips
        trips.MapPost("/", async (SaveTripRequest request, ITripService service, CancellationToken ct) =>
        {
            var errors = TripValidator.Validate(request);
            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            var created = await service.CreateAsync(request, ct);
            return Results.Created($"/api/trips/{created.Id}", created);
        });

        // PUT /api/trips/{id} — o dono e quem pode editar
        trips.MapPut("/{id:guid}", async (Guid id, SaveTripRequest request, ITripService service, CancellationToken ct) =>
        {
            var errors = TripValidator.Validate(request);
            return errors.Count > 0 ? Results.ValidationProblem(errors) : (await service.UpdateAsync(id, request, ct)).ToHttp("Trip");
        });

        // PUT /api/trips/{id}/cover — a fotografia de capa (o ficheiro no corpo do pedido); o dono e quem pode editar
        trips.MapPut("/{id:guid}/cover", async (Guid id, HttpRequest request, ITripService service, CancellationToken ct) =>
            await UploadBody.ReadAsync(request, PostRules.MaxPhotoBytes, ct) is { } file
                ? (await service.SetCoverAsync(id, file, ct)).ToHttp("Cover")
                : Results.Problem(title: PostRules.PhotoTooLarge, statusCode: StatusCodes.Status413PayloadTooLarge))
            .RequireRateLimiting(AuthenticationSetup.UploadPolicy);

        // DELETE /api/trips/{id}/cover
        trips.MapDelete("/{id:guid}/cover", async (Guid id, ITripService service, CancellationToken ct) =>
            (await service.RemoveCoverAsync(id, ct)).ToHttp("Cover"));

        // PUT /api/trips/{id}/landscape — a paisagem do cartaz (null: automática); o dono e quem pode editar
        trips.MapPut("/{id:guid}/landscape", async (Guid id, SetLandscapeRequest request, ITripService service, CancellationToken ct) =>
            request.Landscape is { } landscape && !Enum.IsDefined(landscape)
                ? Results.ValidationProblem(new Dictionary<string, string[]> { ["Landscape"] = ["Escolhe uma paisagem da lista."] })
                : (await service.SetLandscapeAsync(id, request.Landscape, ct)).ToHttp("Landscape"));

        // DELETE /api/trips/{id} — só o dono
        trips.MapDelete("/{id:guid}", async (Guid id, ITripService service, CancellationToken ct) =>
            await service.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        return api;
    }
}
