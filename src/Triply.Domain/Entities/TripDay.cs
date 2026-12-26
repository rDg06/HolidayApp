namespace Triply.Domain.Entities;

/// <summary>Um dia de uma viagem. Só existe se tiver alguma coisa escrita: os outros dias calculam-se das datas.</summary>
public sealed class TripDay
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TripId { get; set; }
    public DateOnly Date { get; set; }

    /// <summary>Onde se passa o dia, em texto livre ("Lagos").</summary>
    public string? Place { get; set; }

    public string? Notes { get; set; }
}
