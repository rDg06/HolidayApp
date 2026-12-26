namespace Triply.Domain.Entities;

/// <summary>Uma publicação que alguém guardou para ver mais tarde. Só essa pessoa o sabe.</summary>
public sealed class SavedPost
{
    public Guid UserId { get; set; }
    public Guid PostId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Uma viagem que alguém guardou para ver mais tarde. Só essa pessoa o sabe.</summary>
public sealed class SavedTrip
{
    public Guid UserId { get; set; }

    /// <summary>A viagem (entrada de férias).</summary>
    public Guid EventId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
