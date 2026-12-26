namespace Triply.Domain.Entities;

/// <summary>Uma reserva da viagem que não é alojamento: voo, transporte, atividade ou outra.</summary>
public sealed class TripBooking : ISharedCost
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TripId { get; set; }

    /// <summary>Posição na lista da viagem.</summary>
    public int SortOrder { get; set; }

    public BookingType Type { get; set; }
    public required string Name { get; set; }
    public DateOnly? Date { get; set; }

    /// <summary>Custo, na moeda da viagem.</summary>
    public decimal? Price { get; set; }

    /// <summary>Código da reserva. Quem só vê a viagem por ser pública não o recebe.</summary>
    public string? Reference { get; set; }

    public string? Url { get; set; }
    public string? Notes { get; set; }

    public Guid? PaidById { get; set; }
    public List<Guid> SplitBetween { get; set; } = [];
}
