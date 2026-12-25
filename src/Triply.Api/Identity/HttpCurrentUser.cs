using System.Security.Claims;
using Triply.Domain.Abstractions;

namespace Triply.Api.Identity;

/// <summary>
/// Lê da sessão a conta que fez o pedido (o Identity guarda o id em <see cref="ClaimTypes.NameIdentifier"/>).
/// Sem sessão, devolve <see cref="Guid.Empty"/>: um id que não corresponde a dados de ninguém.
/// </summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid UserId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;
}
