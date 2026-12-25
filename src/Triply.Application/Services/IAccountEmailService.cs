namespace Triply.Application.Services;

/// <summary>Confirmação de email e recuperação de password, através de links enviados por email.</summary>
public interface IAccountEmailService
{
    /// <summary>
    /// Envia o link de confirmação. Devolve false se já foi enviado um há menos de um minuto.
    /// Não faz nada se o email já estiver confirmado.
    /// </summary>
    Task<bool> SendConfirmationAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Envia o link para escolher uma password nova, se houver uma conta com este email. Quem
    /// chama não fica a saber se a conta existe. Devolve false só quando este servidor não envia emails.
    /// </summary>
    Task<bool> SendPasswordResetAsync(string? email, CancellationToken ct = default);

    /// <summary>
    /// Envia para o email novo um link que faz a mudança, e avisa o email atual. Pede a password.
    /// O email da conta não muda até o link ser aberto. Devolve os erros a mostrar, ou nenhum.
    /// </summary>
    Task<IReadOnlyList<string>> SendEmailChangeAsync(Guid userId, string? newEmail, string? password, CancellationToken ct = default);

    /// <summary>Passa a usar o email novo, com o código do link. Termina todas as sessões.</summary>
    Task<IReadOnlyList<string>> ConfirmEmailChangeAsync(Guid userId, string? token, CancellationToken ct = default);

    /// <summary>Confirma o email com o código do link. Devolve os erros a mostrar, ou nenhum.</summary>
    Task<IReadOnlyList<string>> ConfirmAsync(Guid userId, string? token, CancellationToken ct = default);

    /// <summary>
    /// Escolhe uma password nova com o código do link. Termina todas as sessões, tira o bloqueio
    /// da conta e confirma o email (quem abriu o link tem acesso à caixa de correio).
    /// </summary>
    Task<IReadOnlyList<string>> ResetPasswordAsync(Guid userId, string? token, string? password, CancellationToken ct = default);
}
