using Microsoft.AspNetCore.Identity;

namespace Triply.Infrastructure.Identity;

/// <summary>
/// A conta de um utilizador. O ASP.NET Core Identity trata da autenticação: email, password
/// (só o hash), confirmação de email, bloqueio por tentativas e security stamp. Esta classe
/// acrescenta os dados públicos do perfil.
/// </summary>
/// <remarks>
/// Fica na Infrastructure e não no Domain porque depende do Identity. As outras tabelas guardam
/// apenas o <see cref="IdentityUser{TKey}.Id"/> (<c>UserId</c>), e a API devolve sempre DTOs,
/// nunca esta entidade.
/// O username é o <see cref="IdentityUser{TKey}.UserName"/> do Identity, em minúsculas e
/// único (índice em <c>NormalizedUserName</c>).
/// </remarks>
public sealed class AppUser : IdentityUser<Guid>
{
    public AppUser()
    {
        // Guid v7: ordenado no tempo, o que é melhor para os índices do PostgreSQL
        Id = Guid.CreateVersion7();
        SecurityStamp = Guid.NewGuid().ToString();
    }

    /// <summary>Nome que os outros veem (ex.: "Ana Silva").</summary>
    public string DisplayName { get; set; } = "";

    public string? Bio { get; set; }

    /// <summary>
    /// Chave da fotografia no armazenamento de ficheiros (ex.: "avatars/{guid}.webp"), e não um
    /// endereço: o URL vem de <see cref="Application.Services.IFileStorageService.GetReadUrlAsync"/>.
    /// </summary>
    public string? AvatarUrl { get; set; }

    /// <summary>País, em código ISO 3166-1 alfa-2 (ex.: "PT").</summary>
    public string? CountryCode { get; set; }

    /// <summary>
    /// Perfil privado: a biografia, o país e as viagens públicas só são vistos pelas pessoas que
    /// este utilizador adicionou às suas viagens (ver <see cref="Services.TripAccess"/>).
    /// </summary>
    public bool IsPrivate { get; set; }

    /// <summary>Quem souber o email não encontra esta conta (só pelo nome de utilizador).</summary>
    public bool HideFromEmailSearch { get; set; }

    /// <summary>Só pode ser adicionado a viagens por pessoas que já adicionou às suas.</summary>
    public bool OnlyTrustedCanAdd { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
