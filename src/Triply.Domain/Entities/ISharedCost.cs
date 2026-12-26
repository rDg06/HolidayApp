namespace Triply.Domain.Entities;

/// <summary>
/// Algo que uma pessoa pagou e que se divide em partes iguais. As pessoas guardam-se só pelo id, sem
/// foreign key: se alguém apagar a conta, a parte dela fica nas contas (sem nome). Senão, os
/// saldos dos outros mudavam sozinhos.
/// </summary>
public interface ISharedCost
{
    Guid? PaidById { get; set; }

    /// <summary>Por quem se divide. Vazia: é só de quem pagou.</summary>
    List<Guid> SplitBetween { get; set; }
}
