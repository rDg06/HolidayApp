namespace Triply.Domain.Abstractions;

/// <summary>
/// O utilizador do pedido atual, ou seja, a conta com sessão iniciada.
/// <see cref="Guid.Empty"/> quando não há sessão: um id que não corresponde a dados de ninguém.
/// </summary>
public interface ICurrentUser
{
    Guid UserId { get; }
}
