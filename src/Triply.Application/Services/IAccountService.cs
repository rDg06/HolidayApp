namespace Triply.Application.Services;

/// <summary>
/// Contas: criar, consultar, alterar e apagar, e exportar os dados (RGPD).
/// A sessão (cookie) é tratada pela API. Este serviço só mexe nos dados da conta.
/// </summary>
public interface IAccountService
{
    /// <summary>
    /// Cria a conta. Sem nome de utilizador, faz um a partir do email. Devolve o id da conta
    /// nova, ou os erros a mostrar.
    /// </summary>
    Task<AccountResult> RegisterAsync(RegisterRequest request, CancellationToken ct = default);

    Task<AccountDto?> GetAsync(Guid userId, CancellationToken ct = default);

    /// <summary>Muda o nome que os outros veem.</summary>
    Task<AccountResult> RenameAsync(Guid userId, string? name, CancellationToken ct = default);

    /// <summary>Muda a biografia e o país.</summary>
    Task<AccountResult> UpdateProfileAsync(Guid userId, UpdateProfileRequest request, CancellationToken ct = default);

    /// <summary>
    /// Muda a fotografia de perfil. O ficheiro é validado, cortado em quadrado e convertido, e a
    /// fotografia anterior é apagada.
    /// </summary>
    Task<AccountResult> SetAvatarAsync(Guid userId, byte[] file, CancellationToken ct = default);

    /// <summary>Tira a fotografia de perfil.</summary>
    Task<AccountResult> RemoveAvatarAsync(Guid userId, CancellationToken ct = default);

    /// <summary>Muda as opções de privacidade.</summary>
    Task<AccountResult> UpdatePrivacyAsync(Guid userId, PrivacyDto privacy, CancellationToken ct = default);

    /// <summary>O perfil de alguém, com o que quem tem a sessão iniciada pode ver. Null se não existir.</summary>
    Task<ProfileDto?> GetProfileAsync(string? username, CancellationToken ct = default);

    /// <summary>Muda o nome de utilizador (como os outros te encontram para te adicionar a uma viagem).</summary>
    Task<AccountResult> ChangeUsernameAsync(Guid userId, string? username, CancellationToken ct = default);

    /// <summary>
    /// Muda a password (pede a atual). Muda também o security stamp, por isso as sessões
    /// noutros dispositivos terminam.
    /// </summary>
    Task<AccountResult> ChangePasswordAsync(Guid userId, string? current, string? replacement, CancellationToken ct = default);

    /// <summary>Apaga a conta e todos os seus dados (as foreign keys apagam o resto em cascata).</summary>
    Task DeleteAsync(Guid userId, CancellationToken ct = default);

    /// <summary>Todos os dados da conta, para descarregar (RGPD).</summary>
    Task<object?> ExportAsync(Guid userId, CancellationToken ct = default);
}

/// <summary>Resultado de uma alteração à conta: a conta como ficou, ou os erros a mostrar.</summary>
public sealed record AccountResult(Guid? UserId, AccountDto? Account, IReadOnlyList<string> Errors)
{
    public bool Succeeded => Errors.Count == 0;

    public static AccountResult Ok(Guid userId, AccountDto account) => new(userId, account, []);
    public static AccountResult Failed(params IEnumerable<string> errors) => new(null, null, [.. errors]);
}
