namespace Triply.Domain.Entities;

/// <summary>
/// Uma publicação: uma ou mais fotografias com uma legenda. Quem a pode ver depende do perfil do
/// autor (público ou privado).
/// </summary>
public sealed class Post
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>O autor.</summary>
    public Guid UserId { get; set; }

    public string? Caption { get; set; }

    /// <summary>A viagem de que fala (opcional). Só aparece a quem também pode ver a viagem.</summary>
    public Guid? EventId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Uma fotografia. É enviada antes da publicação: enquanto <see cref="PostId"/> for null é um
/// rascunho, que só o autor vê e que é apagado se não for publicado.
/// </summary>
public sealed class PostMedia
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? PostId { get; set; }

    /// <summary>Quem a enviou.</summary>
    public Guid UserId { get; set; }

    /// <summary>Chaves no armazenamento de ficheiros: a fotografia e uma versão pequena.</summary>
    public required string StorageKey { get; set; }
    public required string ThumbnailKey { get; set; }

    /// <summary>Dimensões da fotografia, para a página reservar o espaço antes de ela chegar.</summary>
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>Posição na publicação, a partir de 0.</summary>
    public int SortOrder { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Alguém gostou de uma publicação. Um por pessoa e publicação.</summary>
public sealed class PostLike
{
    public Guid PostId { get; set; }
    public Guid UserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Um comentário numa publicação. Pode apagá-lo quem o escreveu ou o autor da publicação.</summary>
public sealed class PostComment
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PostId { get; set; }
    public Guid UserId { get; set; }
    public required string Text { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
