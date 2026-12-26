namespace Triply.Application.Services;

/// <summary>Seguir pessoas. Nos perfis privados é preciso que o dono aceite o pedido.</summary>
public interface IFollowService
{
    /// <summary>Segue alguém ou, se o perfil for privado, envia-lhe um pedido. Repetir não muda nada.</summary>
    Task<ServiceResult<FollowDto>> FollowAsync(string username, CancellationToken ct = default);

    /// <summary>Deixa de seguir, ou cancela o pedido.</summary>
    Task<ServiceResult<FollowDto>> UnfollowAsync(string username, CancellationToken ct = default);

    /// <summary>Quem segue esta pessoa, dos mais recentes para os mais antigos. Null se eu não puder ver o perfil.</summary>
    Task<PeoplePageDto?> GetFollowersAsync(string username, int skip, CancellationToken ct = default);

    /// <summary>Quem esta pessoa segue. Null se eu não puder ver o perfil.</summary>
    Task<PeoplePageDto?> GetFollowingAsync(string username, int skip, CancellationToken ct = default);

    /// <summary>Os pedidos para me seguirem que ainda não respondi, do mais antigo para o mais recente.</summary>
    Task<PeoplePageDto> GetRequestsAsync(int skip, CancellationToken ct = default);

    /// <summary>Aceita o pedido. False se já não existir.</summary>
    Task<bool> AcceptAsync(string username, CancellationToken ct = default);

    /// <summary>Recusa o pedido, ou tira alguém dos meus seguidores. A pessoa não é avisada.</summary>
    Task<bool> RemoveFollowerAsync(string username, CancellationToken ct = default);
}
