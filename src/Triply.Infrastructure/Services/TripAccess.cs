using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Triply.Domain.Abstractions;
using Triply.Domain.Entities;
using Triply.Infrastructure.Email;
using Triply.Infrastructure.Identity;
using Triply.Infrastructure.Persistence;

namespace Triply.Infrastructure.Services;

/// <summary>
/// Quem pode ver e mudar uma viagem. Os filtros globais só mostram os teus dados. As viagens a
/// que foste adicionado e as viagens públicas passam por aqui: este código ignora os filtros e
/// aplica as regras.
/// <list type="bullet">
/// <item>Dono: pode tudo.</item>
/// <item>Adicionado com "pode editar": vê e muda o plano.</item>
/// <item>Adicionado com "só ver": vê. Quando a viagem é pública, qualquer conta também vê, exceto
/// se o perfil do dono for privado: aí, só os seguidores que aceitou e as pessoas de confiança dele.</item>
/// </list>
/// As outras entradas do calendário não são viagens e nunca são partilhadas.
/// Esta classe é a proteção contra IDOR: nenhum serviço lê uma viagem de outra pessoa sem passar por aqui.
/// </summary>
internal sealed class TripAccess(TriplyDbContext db, ICurrentUser currentUser, IOptions<EmailOptions> email, IFileStorageService storage)
{
    public Guid Me => currentUser.UserId;

    /// <summary>
    /// A viagem e o que posso fazer com ela. Uma viagem que não posso ver devolve (null, None),
    /// tal como uma que não existe, para não revelar as viagens dos outros.
    /// </summary>
    public async Task<(Trip? Trip, TripRole Role)> FindAsync(Guid tripId, CancellationToken ct)
    {
        var trip = await db.Trips.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(t => t.Id == tripId, ct);
        if (trip is null)
            return (null, TripRole.None);

        if (trip.UserId == Me)
            return (trip, TripRole.Owner);

        var member = await db.TripMembers.AsNoTracking().FirstOrDefaultAsync(m => m.TripId == tripId && m.UserId == Me, ct);
        if (member is not null)
            return (trip, member.CanEdit ? TripRole.Editor : TripRole.Viewer);

        return trip.IsPublic && await CanSeeProfileAsync(trip.UserId, ct) ? (trip, TripRole.PublicViewer) : (null, TripRole.None);
    }

    /// <summary>
    /// As pessoas que confiam em mim: as que me adicionaram a uma viagem delas. O contrário não
    /// conta: senão, bastava alguém adicionar outra pessoa a uma viagem para lhe ver o perfil privado.
    /// </summary>
    private IQueryable<Guid> PeopleWhoTrustMe() =>
        from member in db.TripMembers
        join trip in db.Trips.IgnoreQueryFilters() on member.TripId equals trip.Id
        where member.UserId == Me
        select trip.UserId;

    public Task<bool> TrustsMeAsync(Guid userId, CancellationToken ct) => PeopleWhoTrustMe().AnyAsync(id => id == userId, ct);

    /// <summary>
    /// As pessoas que sigo, sem os pedidos por aceitar. Seguir alguém não faz de mim uma pessoa de
    /// confiança: num perfil público qualquer desconhecido segue, por isso não chega para me
    /// deixarem adicioná-las a viagens.
    /// </summary>
    public IQueryable<Guid> PeopleIFollow() => db.Follows.Where(f => f.FollowerId == Me && f.IsApproved).Select(f => f.FollowingId);

    public async Task<FollowState> FollowStateAsync(Guid userId, CancellationToken ct) =>
        await db.Follows.Where(f => f.FollowerId == Me && f.FollowingId == userId).Select(f => (bool?)f.IsApproved).FirstOrDefaultAsync(ct) switch
        {
            true => FollowState.Following,
            false => FollowState.Requested,
            null => FollowState.None,
        };

    /// <summary>
    /// De quem posso ver o perfil, as publicações e as viagens públicas: eu, os perfis que não são
    /// privados, as pessoas que sigo (num perfil privado, só depois de aceite) e as que confiam em mim. É a única regra, usada pelo feed, pelos perfis e pelas viagens.
    /// </summary>
    public IQueryable<Guid> VisiblePeople()
    {
        var trusting = PeopleWhoTrustMe();
        var following = PeopleIFollow();
        return db.Users.Where(u => !u.IsPrivate || u.Id == Me || following.Contains(u.Id) || trusting.Contains(u.Id)).Select(u => u.Id);
    }

    /// <summary>As publicações que posso ver: as das pessoas cujo perfil posso ver.</summary>
    public IQueryable<Post> VisiblePosts()
    {
        var people = VisiblePeople();
        return db.Posts.Where(p => people.Contains(p.UserId));
    }

    /// <summary>As viagens que posso ver, com as mesmas regras de <see cref="FindAsync"/>.</summary>
    public IQueryable<Trip> VisibleTrips()
    {
        var people = VisiblePeople();
        return db.Trips.IgnoreQueryFilters().Where(t => t.UserId == Me
            || db.TripMembers.Any(m => m.TripId == t.Id && m.UserId == Me)
            || (t.IsPublic && people.Contains(t.UserId)));
    }

    public Task<bool> CanSeeProfileAsync(Guid userId, CancellationToken ct) => VisiblePeople().AnyAsync(id => id == userId, ct);

    public const string ConfirmEmailFirst = "Confirma primeiro o teu email: abre o link que te enviámos, ou pede outro no teu perfil.";

    /// <summary>
    /// Publicar viagens e comentar exige o email confirmado, contra contas falsas e spam. Num
    /// servidor sem envio de emails ninguém o conseguiria confirmar, por isso aí não se exige.
    /// </summary>
    public async Task<bool> CanPublishAsync(CancellationToken ct) =>
        !email.Value.Enabled || await db.Users.AnyAsync(u => u.Id == Me && u.EmailConfirmed, ct);

    /// <summary>As pessoas (por id) que aparecem junto das viagens, sem os emails.</summary>
    public async Task<Dictionary<Guid, PersonDto>> PeopleAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0)
            return [];

        var users = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.UserName, u.DisplayName, u.AvatarUrl })
            .ToListAsync(ct);

        var people = new Dictionary<Guid, PersonDto>();
        foreach (var u in users)
        {
            var avatar = u.AvatarUrl is null ? null : await storage.GetReadUrlAsync(u.AvatarUrl, ct);
            people[u.Id] = new PersonDto(u.UserName ?? "", u.DisplayName, avatar);
        }
        return people;
    }

    /// <summary>Os endereços da capa, ou null se a viagem não tiver.</summary>
    public async Task<CoverDto?> CoverAsync(Trip trip, CancellationToken ct) =>
        trip is { CoverKey: { } large, CoverThumbnailKey: { } small }
            ? new CoverDto(await storage.GetReadUrlAsync(large, ct), await storage.GetReadUrlAsync(small, ct))
            : null;

    /// <summary>Alguém cuja conta já não existe.</summary>
    public static PersonDto Unknown { get; } = new("", "Alguém");
}
