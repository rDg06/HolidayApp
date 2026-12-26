namespace Triply.Domain.Entities;

/// <summary>
/// Um alojamento da viagem: a reserva (referência, preço, link) e o ponto no mapa são o mesmo registo.
/// </summary>
public sealed class TripAccommodation : ISharedCost
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TripId { get; set; }

    /// <summary>Posição na lista da viagem.</summary>
    public int SortOrder { get; set; }

    public required string Name { get; set; }
    public string? Address { get; set; }

    /// <summary>A estadia: existem as duas datas ou nenhuma (ainda está por marcar).</summary>
    public DateOnly? CheckIn { get; set; }
    public DateOnly? CheckOut { get; set; }

    /// <summary>Preço total, na moeda da viagem.</summary>
    public decimal? Price { get; set; }

    /// <summary>Código da reserva. Quem só vê a viagem por ser pública não o recebe.</summary>
    public string? Reference { get; set; }

    public string? Url { get; set; }
    public string? Notes { get; set; }

    /// <summary>O sítio no mapa: existem as duas coordenadas ou nenhuma.</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    public Guid? PaidById { get; set; }
    public List<Guid> SplitBetween { get; set; } = [];
}
