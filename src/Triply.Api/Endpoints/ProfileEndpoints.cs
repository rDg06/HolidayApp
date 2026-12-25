using System.Security.Claims;

namespace Triply.Api.Endpoints;

/// <summary>Perfis públicos. Como o feed, só os vê quem tem sessão iniciada.</summary>
public static class ProfileEndpoints
{
    public static RouteGroupBuilder MapProfileEndpoints(this RouteGroupBuilder api)
    {
        // GET /api/profiles/{username} — as viagens dessa pessoa vêm de /api/feed?user={username}
        api.MapGet("/profiles/{username}", async (string username, ClaimsPrincipal user, IAccountService accounts, CancellationToken ct) =>
            await accounts.GetProfileAsync(username, AccountEndpoints.UserId(user) ?? Guid.Empty, ct) is { } profile
                ? Results.Ok(profile)
                : Results.NotFound())
            .WithTags("Perfis");

        return api;
    }
}
