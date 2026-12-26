namespace Triply.Domain.Entities;

/// <summary>Um gosto numa viagem (o coração no feed). Um por pessoa e viagem.</summary>
public sealed class TripLike
{
    public Guid TripId { get; set; }

    /// <summary>Quem gostou.</summary>
    public Guid UserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
