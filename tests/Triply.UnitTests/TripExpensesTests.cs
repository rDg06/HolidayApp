using Microsoft.Extensions.DependencyInjection;
using Triply.Web.Client.Components;
using Triply.Web.Client.Services;

namespace Triply.UnitTests;

public sealed class TripExpensesTests : BunitContext
{
    private static readonly Guid Trip = Guid.NewGuid();
    private readonly FakeApi _api = new(Trip);
    private static DateOnly Nov(int day) => new(2026, 11, day);

    public TripExpensesTests()
    {
        JSInterop.Setup<bool>("confirm", _ => true).SetResult(true);
        Services.AddSingleton<ICalendarApi>(_api);
    }

    private IRenderedComponent<TripExpenses> RenderExpenses(DateOnly? today = null) => Render<TripExpenses>(p => p
        .Add(x => x.TripId, Trip).Add(x => x.Money, _api.Money).Add(x => x.Plan, new VacationPlanDto
        {
            Bookings = [new() { Name = "Museu", Type = BookingType.Activity, Cost = 30 }],
        })
        .Add(x => x.TripStart, Nov(2)).Add(x => x.TripEnd, Nov(6)).Add(x => x.MyUsername, "ana").Add(x => x.Today, today ?? Nov(3)));

    [Fact]
    public void Adding_an_expense_saves_it_at_once_and_clears_the_form()
    {
        var cut = RenderExpenses();
        cut.Find("input[aria-label='Valor']").Change("12.50");
        cut.Find("input[aria-label='Descrição da despesa']").Change("Jantar");
        cut.Find("form").Submit();

        Assert.Equal(new SaveExpenseRequest(ExpenseCategory.Food, "Jantar", 12.5m, "EUR", null, Nov(3), "ana"), _api.LastExpense! with { SplitBetween = null });
        Assert.Equal(["ana", "rui"], _api.LastExpense!.SplitBetween!); // por omissão, por todos
        Assert.Contains("Jantar", cut.Find(".expense-item").TextContent);
        Assert.Contains("dividida por Ana, Rui", cut.Find(".expense-item").TextContent);
        Assert.Contains("Museu", cut.Find(".from-booking").TextContent);
        Assert.Equal("", cut.Find("input[aria-label='Valor']").GetAttribute("value") ?? "");
    }

    [Fact]
    public void Before_the_trip_the_day_starts_empty()
    {
        var cut = RenderExpenses(Nov(1));
        cut.Find("input[aria-label='Valor']").Change("5");
        cut.Find("form").Submit();
        Assert.Null(_api.LastExpense!.Date);
    }

    [Fact]
    public void Another_currency_asks_for_the_rate_and_remembers_it()
    {
        var cut = RenderExpenses();
        Assert.Empty(cut.FindAll("input[aria-label='Taxa de câmbio']"));

        cut.Find("input[aria-label='Valor']").Change("100");
        cut.Find("select[aria-label='Moeda da despesa']").Change("USD");
        cut.Find("form").Submit();
        Assert.Null(_api.LastExpense!.Rate);
        Assert.Contains("falta a taxa", cut.Markup);
        Assert.Contains("1 despesa que não conta", cut.Markup);

        cut.Find("button[aria-label='Mudar Alimentação']").Click();
        cut.Find("input[aria-label='Taxa de câmbio']").Input("0.90000000");
        Assert.Contains("= 90,00 €", cut.Find(".rate").TextContent);
        cut.Find("form").Submit();
        Assert.DoesNotContain("falta a taxa", cut.Markup);

        // A despesa seguinte nesta moeda já traz a taxa
        Assert.Equal("0.9", cut.Find("input[aria-label='Taxa de câmbio']").GetAttribute("value"));
    }

    private static string? Rate(IRenderedComponent<TripExpenses> cut) => cut.Find("input[aria-label='Taxa de câmbio']").GetAttribute("value");

    [Fact]
    public void The_rate_of_the_day_is_filled_in_and_follows_the_day()
    {
        _api.Rates[Nov(3)] = 0.90000000m;
        _api.Rates[Nov(4)] = 0.91m;
        var cut = RenderExpenses();
        cut.Find("input[aria-label='Valor']").Change("100");
        cut.Find("select[aria-label='Moeda da despesa']").Change("USD");
        Assert.Equal("0.9", Rate(cut));
        Assert.Contains("Taxa de 3 nov 2026", cut.Find(".rate").TextContent);

        cut.Find("input[aria-label='Dia da despesa']").Change("2026-11-04");
        Assert.Equal("0.91", Rate(cut));
        cut.Find("form").Submit();
        Assert.Equal(0.91m, _api.LastExpense!.Rate);
    }

    [Fact]
    public void A_rate_typed_by_hand_stays_until_the_other_one_is_chosen()
    {
        _api.Rates[Nov(3)] = 0.9m;
        _api.Rates[Nov(4)] = 0.91m;
        var cut = RenderExpenses();
        cut.Find("input[aria-label='Valor']").Change("100");
        cut.Find("select[aria-label='Moeda da despesa']").Change("USD");
        cut.Find("input[aria-label='Taxa de câmbio']").Input("0.95");
        cut.Find("input[aria-label='Dia da despesa']").Change("2026-11-04");
        Assert.Equal("0.95", Rate(cut));

        cut.Find("form").Submit();
        cut.Find("button[aria-label='Mudar Alimentação']").Click();
        Assert.Equal("0.95", Rate(cut)); // a que ficou gravada
        Assert.Contains("0,91", cut.Find(".use-rate").TextContent);
        cut.Find(".use-rate").Click();
        Assert.Equal("0.91", Rate(cut));
        Assert.Empty(cut.FindAll(".use-rate"));
    }

    [Fact]
    public void Saving_waits_for_a_rate_still_on_its_way()
    {
        _api.Rates[Nov(3)] = 0.9m;
        _api.RateDelay = new();
        var cut = RenderExpenses();
        cut.Find("input[aria-label='Valor']").Change("100");
        cut.Find("select[aria-label='Moeda da despesa']").Change("USD");
        Assert.Contains("A procurar a taxa", cut.Find(".rate").TextContent);
        cut.Find("form").Submit();
        Assert.Null(_api.LastExpense);

        _api.RateDelay.SetResult();
        cut.WaitForAssertion(() => Assert.Equal(0.9m, _api.LastExpense?.Rate));
        Assert.Single(_api.Money.Expenses);
    }

    [Fact]
    public void Missing_rates_can_be_filled_in_at_once()
    {
        ExpenseDto Dollars(int day) => new(Guid.NewGuid(), ExpenseCategory.Food, $"Dia {day}", 100, "USD", null, null, Nov(day), null);
        _api.Money = _api.Money with { Expenses = [Dollars(3), Dollars(4)] };
        _api.Rates[Nov(3)] = 0.9m;
        var cut = RenderExpenses();
        cut.Find(".missing-rate button").Click();
        Assert.Contains("= 90,00 €", cut.Markup);
        Assert.Contains("Não foi possível encontrar todas", cut.Find("[role=alert]").TextContent);

        _api.Rates[Nov(4)] = 0.9m;
        cut.Find(".missing-rate button").Click();
        Assert.Empty(cut.FindAll(".missing-rate"));
        Assert.Empty(cut.FindAll("[role=alert]"));
    }

    [Fact]
    public void An_error_keeps_what_was_typed()
    {
        _api.ExpenseError = "Sem ligação.";
        var cut = RenderExpenses();
        cut.Find("input[aria-label='Valor']").Change("5");
        cut.Find("form").Submit();

        Assert.Contains("Sem ligação.", cut.Find("[role=alert]").TextContent);
        Assert.Equal("5", cut.Find("input[aria-label='Valor']").GetAttribute("value"));
    }

    [Fact]
    public void Someone_who_left_can_still_be_the_payer_of_an_old_expense()
    {
        _api.Money = _api.Money with { Expenses = [new(Guid.NewGuid(), ExpenseCategory.Other, "Táxi", 9, "EUR", null, 9, null, new PersonDto("eva", "Eva"))], Former = [new("eva", "Eva")] };
        var cut = RenderExpenses();
        Assert.DoesNotContain("Eva", cut.Find("select[aria-label='Quem pagou']").TextContent);

        cut.Find("button[aria-label='Mudar Táxi']").Click();
        Assert.Contains("Eva", cut.Find("select[aria-label='Quem pagou']").TextContent);

        cut.Find("button[aria-label='Apagar Táxi']").Click();
        Assert.Empty(_api.Money.Expenses);
    }

    [Fact]
    public void The_split_can_leave_people_out_and_goes_back_to_everyone()
    {
        var cut = RenderExpenses();
        cut.Find("input[aria-label='Valor']").Change("30");
        Assert.Contains("15,00 € a cada pessoa", cut.Find(".split-people").TextContent);

        cut.FindAll(".split-people input")[1].Change(false);
        Assert.Contains("só de quem pagou", cut.Find(".split-people").TextContent);
        cut.Find("form").Submit();
        Assert.Equal(["ana"], _api.LastExpense!.SplitBetween!);
        Assert.DoesNotContain("dividida", cut.Find(".expense-item").TextContent);
        Assert.All(cut.FindAll(".split-people input"), i => Assert.True(i.HasAttribute("checked")));

        cut.Find("select[aria-label='Quem pagou']").Change("");
        Assert.Empty(cut.FindAll(".split-people"));
        cut.Find("input[aria-label='Valor']").Change("5");
        cut.Find("form").Submit();
        Assert.Equal((null, 0), (_api.LastExpense!.PaidBy, _api.LastExpense.SplitBetween!.Count));
    }

    [Fact]
    public void A_debt_becomes_a_payment()
    {
        var (ana, rui) = (_api.Money.People[0], _api.Money.People[1]);
        _api.Money = _api.Money with { Balances = [new(ana, 40, 20, 20), new(rui, 0, 20, -20)], Debts = [new(rui, ana, 20)] };
        IRenderedComponent<TripAccounts>? cut = null;
        cut = Render<TripAccounts>(p => p.Add(x => x.TripId, Trip).Add(x => x.Money, _api.Money).Add(x => x.MyUsername, "ana")
            .Add(x => x.MoneyChanged, m => cut!.Render(q => q.Add(x => x.Money, m))));
        Assert.Contains("Rui deve 20,00 € a Ana (eu)", cut.Find(".transfers").TextContent);

        cut.Find("button[aria-label='Registar pagamento de Rui a Ana']").Click();
        cut.Find("input[aria-label='Valor do pagamento']").Change("12.5");
        cut.Find("form").Submit();

        Assert.Equal(("rui", "ana", 12.5m), (_api.LastPayment!.From, _api.LastPayment.To, _api.LastPayment.Amount));
        Assert.Empty(cut.FindAll("form"));
        Assert.Contains("Rui pagou 12,50 € a Ana", cut.Find(".transfers").TextContent);
        cut.Find("button[aria-label='Apagar o pagamento de Rui a Ana']").Click();
        Assert.Empty(_api.Money.Payments);
    }

    [Fact]
    public void A_booking_says_who_paid_only_when_it_has_a_cost()
    {
        var booking = new PlanBookingDto { Name = "TP1" };
        var cut = Render<PlanBookings>(p => p.Add(x => x.Bookings, [booking]).Add(x => x.Money, _api.Money));
        Assert.Empty(cut.FindAll(".cost-split"));

        cut.Find("input[aria-label='Custo (€)']").Change("100");
        cut.Find("select[aria-label='Quem pagou']").Change("rui");
        Assert.Equal("rui", booking.PaidBy);
        Assert.Equal(["ana", "rui"], booking.SplitBetween);
    }

    [Fact]
    public void The_budget_compares_with_what_was_spent()
    {
        _api.Money = _api.Money with { Budget = [new(ExpenseCategory.Lodging, 300, "Hotel")] };
        var cut = Render<TripBudget>(p => p.Add(x => x.TripId, Trip).Add(x => x.Money, _api.Money)
            .Add(x => x.Spent, [new(ExpenseCategory.Food, 120m), new(ExpenseCategory.Flights, 30m)]));

        Assert.Equal("Voos", cut.Find(".budget-name").TextContent);
        cut.Find("input[aria-label='Orçamento para Alimentação (€)']").Change("100");

        Assert.Equal(100, _api.Money.Budget.Single(b => b.Category == ExpenseCategory.Food).Amount);
        Assert.Contains("+20,00 €", cut.Markup);
        Assert.Contains("400,00 €", cut.Find(".budget-totals").TextContent);
        Assert.Contains("250,00 €", cut.Find(".under").TextContent);

        cut.Find("input[aria-label='Orçamento para Alojamento (€)']").Change("350");
        Assert.Equal("Hotel", _api.Money.Budget.Single(b => b.Category == ExpenseCategory.Lodging).Notes); // mudar o valor não perde as notas
    }
}
