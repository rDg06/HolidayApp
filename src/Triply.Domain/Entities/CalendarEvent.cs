namespace Triply.Domain.Entities;

/// <summary>
/// Uma entrada do calendário que não é uma viagem (compromisso pessoal ou outra). As férias são
/// viagens e estão em <see cref="Trip"/>.
/// </summary>
public sealed class CalendarEvent
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>O dono.</summary>
    public Guid UserId { get; set; }

    public required string Title { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }

    /// <summary>Nunca <see cref="EventType.Vacation"/>.</summary>
    public EventType Type { get; set; } = EventType.Personal;
    public string? Notes { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAtUtc { get; set; }
}
