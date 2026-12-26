namespace Triply.Api.Endpoints;

/// <summary>Seguir pessoas, e os pedidos para me seguirem.</summary>
public static class FollowEndpoints
{
    public static RouteGroupBuilder MapFollowEndpoints(this RouteGroupBuilder api)
    {
        var profile = api.MapGroup("/profiles/{username}").WithTags("Seguidores");

        // PUT /api/profiles/{username}/follow — segue, ou pede para seguir se o perfil for privado; DELETE — deixa de seguir
        profile.MapPut("/follow", async (string username, IFollowService service, CancellationToken ct) =>
            (await service.FollowAsync(username, ct)).ToHttp("Username"));
        profile.MapDelete("/follow", async (string username, IFollowService service, CancellationToken ct) =>
            (await service.UnfollowAsync(username, ct)).ToHttp("Username"));

        // As listas só existem para quem pode ver o perfil
        profile.MapGet("/followers", async (string username, int? skip, IFollowService service, CancellationToken ct) =>
            await service.GetFollowersAsync(username, skip ?? 0, ct) is { } page ? Results.Ok(page) : Results.NotFound());
        profile.MapGet("/following", async (string username, int? skip, IFollowService service, CancellationToken ct) =>
            await service.GetFollowingAsync(username, skip ?? 0, ct) is { } page ? Results.Ok(page) : Results.NotFound());

        var me = api.MapGroup("/me").WithTags("Seguidores");

        me.MapGet("/follow-requests", async (int? skip, IFollowService service, CancellationToken ct) =>
            Results.Ok(await service.GetRequestsAsync(skip ?? 0, ct)));

        // PUT /api/me/followers/{username} — aceita o pedido; DELETE — recusa-o, ou tira a pessoa dos meus seguidores
        me.MapPut("/followers/{username}", async (string username, IFollowService service, CancellationToken ct) =>
            await service.AcceptAsync(username, ct) ? Results.NoContent() : Results.NotFound());
        me.MapDelete("/followers/{username}", async (string username, IFollowService service, CancellationToken ct) =>
            await service.RemoveFollowerAsync(username, ct) ? Results.NoContent() : Results.NotFound());

        return api;
    }
}
