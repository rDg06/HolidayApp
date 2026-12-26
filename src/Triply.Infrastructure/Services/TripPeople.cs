using Microsoft.EntityFrameworkCore;
using Triply.Application;
using Triply.Domain.Entities;
using Triply.Infrastructure.Persistence;

namespace Triply.Infrastructure.Services;

/// <summary>
/// As pessoas nas contas de uma viagem: quem participa e quem já saiu mas ainda aparece em despesas,
/// reservas ou pagamentos. Para fora vai o nome de utilizador, nunca o id; uma conta apagada, que já não o tem, vai
/// com <see cref="DeletedKey"/>.
/// </summary>
internal static class TripPeople
{
    /// <summary>Um "nome de utilizador" que nenhuma conta pode ter, por causa do "#".</summary>
    private static string DeletedKey(Guid id) => $"#{id:N}";

    public static PersonDto Deleted(Guid id) => new(DeletedKey(id), "Conta apagada");

    /// <summary>O dono e as pessoas adicionadas.</summary>
    public static async Task<List<Guid>> ParticipantsAsync(TriplyDbContext db, Trip trip, CancellationToken ct) =>
        [trip.UserId, .. await db.TripMembers.Where(m => m.TripId == trip.Id).OrderBy(m => m.AddedAtUtc).Select(m => m.UserId).ToListAsync(ct)];

    /// <summary>Toda a gente que pode entrar nas contas, por nome de utilizador: quem participa e quem já lá está.</summary>
    public static async Task<Dictionary<string, Guid>> KnownAsync(TriplyDbContext db, Trip trip, CancellationToken ct)
    {
        var ids = (await ParticipantsAsync(db, trip, ct)).ToHashSet();
        ids.UnionWith(In(await db.TripExpenses.AsNoTracking().Where(e => e.TripId == trip.Id).ToListAsync(ct)));
        ids.UnionWith(In(await db.TripAccommodations.AsNoTracking().Where(e => e.TripId == trip.Id).ToListAsync(ct)));
        ids.UnionWith(In(await db.TripBookings.AsNoTracking().Where(e => e.TripId == trip.Id).ToListAsync(ct)));
        foreach (var payment in await db.TripPayments.AsNoTracking().Where(p => p.TripId == trip.Id).ToListAsync(ct))
            ids.UnionWith([payment.FromId, payment.ToId]);
        return (await UsernamesAsync(db, ids, ct)).ToDictionary(x => x.Value, x => x.Key);
    }

    /// <summary>Os ids que aparecem nestes custos.</summary>
    public static IEnumerable<Guid> In(IEnumerable<ISharedCost> costs) =>
        costs.SelectMany(c => c.PaidById is { } payer ? c.SplitBetween.Append(payer) : c.SplitBetween);

    public static async Task<Dictionary<Guid, string>> UsernamesAsync(TriplyDbContext db, IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0)
            return [];

        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.UserName, ct);
        return ids.ToDictionary(id => id, id => names.GetValueOrDefault(id) ?? DeletedKey(id));
    }
}
