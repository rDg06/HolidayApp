namespace Triply.Domain.Entities;

/// <summary>Uma tarefa da viagem, como renovar o passaporte ou comprar bilhetes.</summary>
public sealed class TripTask
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TripId { get; set; }

    /// <summary>Posição na lista da viagem.</summary>
    public int SortOrder { get; set; }

    public required string Text { get; set; }
    public bool Done { get; set; }

    /// <summary>Até quando deve estar feita. Costuma ser antes da viagem.</summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>Quem a vai fazer: alguém da viagem. Fica sem valor se a pessoa sair ou apagar a conta.</summary>
    public Guid? AssignedToId { get; set; }
}
