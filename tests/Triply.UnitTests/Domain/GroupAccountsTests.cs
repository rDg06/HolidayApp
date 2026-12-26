using Triply.Domain.Money;

namespace Triply.UnitTests.Domain;

public sealed class GroupAccountsTests
{
    private static Guid P(int n) => new(n, 0, 0, new byte[8]);
    private static PersonAccount Open(int n, decimal balance) => new(P(n), 0, 0, balance);

    [Theory]
    [InlineData(10, 3)]
    [InlineData(0.01, 4)]
    [InlineData(100, 7)]
    [InlineData(99.99, 6)]
    public void Shares_always_add_up_and_differ_by_a_cent_at_most(double amount, int people)
    {
        var shares = GroupAccounts.Split((decimal)amount, Enumerable.Range(1, people).Select(P)).Select(s => s.Share).ToList();
        Assert.Equal((decimal)amount, shares.Sum());
        Assert.True(shares.Max() - shares.Min() <= 0.01m);
    }

    [Fact]
    public void Balances_count_costs_and_payments()
    {
        // 1 paga 90 pelos três; 2 paga 30 só por si; 3 já deu 10 ao 1
        var accounts = GroupAccounts.Balances(
            [new(90, P(1), [P(1), P(2), P(3)]), new(30, P(2), [])],
            [new(P(3), P(1), 10)]).ToDictionary(a => a.Person);

        Assert.Equal(new PersonAccount(P(1), 90, 30, 50), accounts[P(1)]);
        Assert.Equal(new PersonAccount(P(2), 30, 60, -30), accounts[P(2)]);
        Assert.Equal(new PersonAccount(P(3), 0, 30, -20), accounts[P(3)]);
        Assert.Equal([new(P(2), P(1), 30), new(P(3), P(1), 20)], GroupAccounts.Settle(accounts.Values));
    }

    [Fact]
    public void Finds_the_fewest_transfers()
    {
        // Pagar sempre do maior devedor ao maior credor dava 4; {6,-6} e {5,4,-9}... acertam-se em 3
        List<PersonAccount> open = [Open(1, 6), Open(2, 5), Open(3, 4), Open(4, -6), Open(5, -9)];
        var transfers = GroupAccounts.Settle(open);
        Assert.Equal(3, transfers.Count);
        Settles(open, transfers);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(12)]
    [InlineData(40)]
    public void Everyone_ends_at_zero(int people)
    {
        var random = new Random(people);
        for (var round = 0; round < 10; round++)
        {
            var costs = Enumerable.Range(0, 30).Select(_ => new SharedCost(random.Next(1, 100_000) / 100m, P(random.Next(1, people + 1)),
                Enumerable.Range(1, people).Where(_ => random.Next(2) == 0).Select(P).ToList()));
            var accounts = GroupAccounts.Balances(costs, []);
            Assert.Equal(0, accounts.Sum(a => a.Balance));

            var transfers = GroupAccounts.Settle(accounts);
            Assert.True(transfers.Count < people);
            Settles(accounts, transfers);
        }
    }

    private static void Settles(List<PersonAccount> accounts, List<Transfer> transfers)
    {
        Assert.All(transfers, t => Assert.True(t.Amount > 0));
        foreach (var account in accounts)
            Assert.Equal(0, account.Balance + transfers.Where(t => t.From == account.Person).Sum(t => t.Amount) - transfers.Where(t => t.To == account.Person).Sum(t => t.Amount));
    }
}
