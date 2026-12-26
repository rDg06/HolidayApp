namespace Triply.Domain.Entities;

/// <summary>Um comentário numa viagem. Pode apagá-lo quem o escreveu e o dono da viagem.</summary>
public sealed class TripComment
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid TripId { get; set; }

    /// <summary>Quem o escreveu.</summary>
    public Guid UserId { get; set; }

    public required string Text { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
