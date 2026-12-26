namespace Triply.Domain.Entities;

/// <summary>
/// Uma viagem. No calendário aparece como férias e os dias úteis dela descontam nos dias de férias
/// do dono. As reservas, os locais, os dias, as tarefas e as despesas estão em <see cref="VacationPlan"/>.
/// </summary>
public sealed class Trip
{
    public const string DefaultCurrency = "EUR";

    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>O dono.</summary>
    public Guid UserId { get; set; }

    public required string Title { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }

    /// <summary>Para onde é, em texto livre ("Algarve", "Roma e Florença").</summary>
    public string? Destination { get; set; }

    /// <summary>País (código ISO 3166-1 alfa-2).</summary>
    public string? CountryCode { get; set; }

    /// <summary>Moeda dos valores do plano (código ISO 4217).</summary>
    public string Currency { get; set; } = DefaultCurrency;

    /// <summary>Apresentação da viagem: vê-a quem pode ver a viagem.</summary>
    public string? Description { get; set; }

    /// <summary>Fotografia de capa: a chave do ficheiro grande no armazenamento. Vê-a quem pode ver a viagem.</summary>
    public string? CoverKey { get; set; }

    /// <summary>A chave da versão pequena da capa. Existe sempre que <see cref="CoverKey"/> existe.</summary>
    public string? CoverThumbnailKey { get; set; }

    /// <summary>
    /// A paisagem do cartaz que aparece quando não há fotografia de capa. Null: escolhe-a a aplicação,
    /// pelo destino e pelo país.
    /// </summary>
    public Landscape? Landscape { get; set; }

    /// <summary>Notas de quem participa: não aparecem a quem só vê a viagem por ser pública.</summary>
    public string? Notes { get; set; }

    /// <summary>
    /// Pública: vê-a quem pode ver o perfil do dono. Por omissão é privada: só o dono e as pessoas
    /// adicionadas (<see cref="TripMember"/>).
    /// </summary>
    public bool IsPublic { get; set; }

    /// <summary>Quando passou a pública pela última vez: o feed mostra primeiro as mais recentes.</summary>
    public DateTime? PublishedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Quando mudaram os dados da viagem (não o plano). Serve de versão.</summary>
    public DateTime? UpdatedAtUtc { get; set; }
}
