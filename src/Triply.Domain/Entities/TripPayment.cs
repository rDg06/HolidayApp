namespace Triply.Domain.Entities;

/// <summary>
/// Um acerto de contas: dinheiro que uma pessoa da viagem deu a outra, na moeda da viagem. É só um
/// registo: a aplicação não move dinheiro. As pessoas não têm foreign key, tal como em <see cref="ISharedCost"/>.
/// </summary>
public sealed class TripPayment
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TripId { get; set; }
    public Guid FromId { get; set; }
    public Guid ToId { get; set; }
    public decimal Amount { get; set; }
    public DateOnly Date { get; set; }

    /// <summary>Quem o registou. Sem valor se a conta já não existir.</summary>
    public Guid? CreatedById { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
