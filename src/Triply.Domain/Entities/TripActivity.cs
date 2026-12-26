namespace Triply.Domain.Entities;

/// <summary>
/// Uma atividade do itinerário: um local a visitar, um transporte ou outra coisa qualquer ("Jantar
/// com a Marta"). O sítio no mapa, o dia e a hora são opcionais.
/// </summary>
/// <remarks>
/// Tem a data, e não o id de um <see cref="TripDay"/>, porque pode ainda não ter dia e porque só há
/// uma linha em TripDays para os dias com notas.
/// </remarks>
public sealed class TripActivity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TripId { get; set; }

    /// <summary>O dia. Sem dia, ainda está por marcar (ou, num transporte, serve para todos os dias).</summary>
    public DateOnly? Date { get; set; }

    /// <summary>Posição na lista da viagem: é também a ordem do percurso de cada dia.</summary>
    public int SortOrder { get; set; }

    public required string Title { get; set; }

    /// <summary>Visita ou transporte. O alojamento não é uma atividade.</summary>
    public PlaceKind Kind { get; set; }

    /// <summary>O sítio no mapa: existem as duas coordenadas ou nenhuma.</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    public TimeOnly? StartTime { get; set; }

    /// <summary>Só existe com hora de início. Pode ser menor do que ela: acaba depois da meia-noite.</summary>
    public TimeOnly? EndTime { get; set; }

    public string? Notes { get; set; }
    public string? Url { get; set; }
    public bool Visited { get; set; }
}
