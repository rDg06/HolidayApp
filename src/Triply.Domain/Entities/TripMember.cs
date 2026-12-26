namespace Triply.Domain.Entities;

/// <summary>
/// Uma pessoa adicionada à viagem de outra. Vê a viagem mesmo que seja privada e, com
/// <see cref="CanEdit"/>, pode mudar o plano. Só o dono adiciona ou tira pessoas, torna a viagem
/// pública ou a apaga.
/// </summary>
public sealed class TripMember
{
    public Guid TripId { get; set; }

    /// <summary>A pessoa adicionada.</summary>
    public Guid UserId { get; set; }

    /// <summary>Pode mudar o plano. Senão, só vê.</summary>
    public bool CanEdit { get; set; }

    public DateTime AddedAtUtc { get; set; } = DateTime.UtcNow;
}
