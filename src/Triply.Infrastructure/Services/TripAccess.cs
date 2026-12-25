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
/// <item>Adicionado com "só ver": vê. Quando a viagem é pública, qualquer conta também vê.</item>
/// </list>
/// Só as férias são viagens: as outras entradas nunca são partilhadas.
/// Esta classe é a proteção contra IDOR: nenhum serviço lê uma viagem de outra pessoa sem passar por aqui.
/// </summary>
internal sealed class TripAccess(TriplyDbContext db, ICurrentUser currentUser, IOptions<EmailOptions> email, IFileStorageService storage)
{
    public Guid Me => currentUser.UserId;

    /// <summary>
    /// A viagem e o que posso fazer com ela. Uma viagem que não posso ver devolve (null, None),
    /// tal como uma que não existe, para não revelar as viagens dos outros.
    /// </summary>
    public async Task<(CalendarEvent? Event, TripRole Role)> FindAsync(Guid eventId, CancellationToken ct)
    {
        var ev = await db.Events.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, ct);
        if (ev is null)
            return (null, TripRole.None);

        if (ev.UserId == Me)
            return (ev, TripRole.Owner);

        if (ev.Type != EventType.Vacation)
            return (null, TripRole.None);

        var member = await db.TripMembers.AsNoTracking().FirstOrDefaultAsync(m => m.EventId == eventId && m.UserId == Me, ct);
        if (member is not null)
            return (ev, member.CanEdit ? TripRole.Editor : TripRole.Viewer);

        return ev.IsPublic ? (ev, TripRole.PublicViewer) : (null, TripRole.None);
    }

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

    /// <summary>Alguém cuja conta já não existe.</summary>
    public static PersonDto Unknown { get; } = new("", "Alguém");
}
