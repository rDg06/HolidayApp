namespace Triply.Domain.Entities;

/// <summary>
/// Alguém segue outra pessoa. Num perfil privado começa por ser um pedido: só conta depois de o
/// dono do perfil o aceitar.
/// </summary>
public sealed class Follow
{
    /// <summary>Quem segue.</summary>
    public Guid FollowerId { get; set; }

    /// <summary>Quem é seguido.</summary>
    public Guid FollowingId { get; set; }

    /// <summary>False: é um pedido à espera de resposta.</summary>
    public bool IsApproved { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
