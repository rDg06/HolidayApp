namespace Triply.Domain.Money;

/// <summary>Um custo pago por uma pessoa e dividido por várias. Sem ninguém na divisão, é só de quem pagou.</summary>
public sealed record SharedCost(decimal Amount, Guid PaidBy, IReadOnlyCollection<Guid> SplitBetween);

/// <summary>Dinheiro que uma pessoa entregou (ou deve entregar) a outra.</summary>
public sealed record Transfer(Guid From, Guid To, decimal Amount);

/// <param name="Paid">O que pagou.</param>
/// <param name="Share">O que lhe cabe.</param>
/// <param name="Balance">Positivo: tem a receber. Negativo: deve. Já conta com os pagamentos entre as pessoas.</param>
public sealed record PersonAccount(Guid Person, decimal Paid, decimal Share, decimal Balance);

/// <summary>As contas de um grupo. Todos os valores estão na mesma moeda, com duas casas decimais.</summary>
public static class GroupAccounts
{
    /// <summary>Até este número de pessoas com saldo procura-se a melhor solução; acima disso, uma boa.</summary>
    private const int MaxExact = 12;

    public static List<PersonAccount> Balances(IEnumerable<SharedCost> costs, IEnumerable<Transfer> payments)
    {
        var people = new Dictionary<Guid, (decimal Paid, decimal Share, decimal Settled)>();
        void Add(Guid person, decimal paid = 0, decimal share = 0, decimal settled = 0)
        {
            var (p, s, t) = people.GetValueOrDefault(person);
            people[person] = (p + paid, s + share, t + settled);
        }

        foreach (var cost in costs)
        {
            Add(cost.PaidBy, paid: cost.Amount);
            foreach (var (person, share) in Split(cost.Amount, cost.SplitBetween.Count == 0 ? [cost.PaidBy] : cost.SplitBetween))
                Add(person, share: share);
        }

        foreach (var payment in payments)
        {
            Add(payment.From, settled: payment.Amount);
            Add(payment.To, settled: -payment.Amount);
        }

        return people.Select(p => new PersonAccount(p.Key, p.Value.Paid, p.Value.Share, p.Value.Paid - p.Value.Share + p.Value.Settled)).ToList();
    }

    /// <summary>
    /// Partes iguais, ao cêntimo. Os cêntimos que sobram (10 € por 3) vão um a cada pessoa, a começar
    /// numa que depende do valor, para não calharem sempre à mesma. A soma dá sempre o total.
    /// </summary>
    public static IEnumerable<(Guid Person, decimal Share)> Split(decimal amount, IEnumerable<Guid> people)
    {
        var ids = people.Distinct().Order().ToList();
        var cents = (long)Math.Round(amount * 100);
        var (each, left) = (cents / ids.Count, cents % ids.Count);
        var first = each % ids.Count;
        return ids.Select((id, i) => (id, (each + ((i - first + ids.Count) % ids.Count < left ? 1 : 0)) / 100m));
    }

    /// <summary>
    /// Quem paga a quem para ficarem todos a zero, com o menor número de transferências. Um grupo de n
    /// pessoas acerta-se com n - 1 transferências, por isso procura-se o maior número de grupos
    /// cujos saldos somem zero.
    /// </summary>
    public static List<Transfer> Settle(IEnumerable<PersonAccount> accounts)
    {
        var open = accounts.Where(a => a.Balance != 0).OrderBy(a => a.Person).ToList();
        return open.Count > MaxExact ? SettleGroup(open) : ZeroSumGroups(open).SelectMany(SettleGroup).ToList();
    }

    private static List<List<PersonAccount>> ZeroSumGroups(List<PersonAccount> open)
    {
        // groups[conjunto] = quantos subgrupos de soma zero se conseguem ir fechando dentro dele
        var sums = new decimal[1 << open.Count];
        var groups = new int[1 << open.Count];
        for (var set = 1; set < sums.Length; set++)
        {
            var last = System.Numerics.BitOperations.TrailingZeroCount(set);
            sums[set] = sums[set & (set - 1)] + open[last].Balance;
            for (var i = 0; i < open.Count; i++)
                if ((set >> i & 1) == 1)
                    groups[set] = Math.Max(groups[set], groups[set ^ (1 << i)]);
            if (sums[set] == 0)
                groups[set]++;
        }

        // Desfaz o caminho: tira uma pessoa de cada vez e fecha o grupo quando o resto soma zero
        var result = new List<List<PersonAccount>>();
        var group = new List<PersonAccount>();
        for (var set = sums.Length - 1; set > 0;)
        {
            var target = groups[set] - (sums[set] == 0 ? 1 : 0);
            var i = Enumerable.Range(0, open.Count).First(x => (set >> x & 1) == 1 && groups[set ^ (1 << x)] == target);
            group.Add(open[i]);
            set ^= 1 << i;
            if (sums[set] == 0)
            {
                result.Add(group);
                group = [];
            }
        }
        return result;
    }

    /// <summary>Quem deve mais paga a quem tem mais a receber, até acabar.</summary>
    private static List<Transfer> SettleGroup(List<PersonAccount> group)
    {
        var left = group.ToDictionary(a => a.Person, a => a.Balance);
        var transfers = new List<Transfer>();
        while (true)
        {
            var from = left.OrderBy(x => x.Value).ThenBy(x => x.Key).FirstOrDefault();
            var to = left.OrderByDescending(x => x.Value).ThenBy(x => x.Key).FirstOrDefault();
            var amount = Math.Min(-from.Value, to.Value);
            if (amount <= 0)
                return transfers;
            left[from.Key] += amount;
            left[to.Key] -= amount;
            transfers.Add(new Transfer(from.Key, to.Key, amount));
        }
    }
}
