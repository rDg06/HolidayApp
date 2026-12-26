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

        Assert.Equal(new SaveExpenseRequest(ExpenseCategory.Food, "Jantar", 12.5m, "EUR", null, Nov(3), "ana"), _api.LastExpense);
        Assert.Contains("Jantar", cut.Find(".expense-item").TextContent);
        Assert.Contains("12,50 €", cut.Find(".per-person").TextContent);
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
        _api.Money = _api.Money with { Expenses = [new(Guid.NewGuid(), ExpenseCategory.Other, "Táxi", 9, "EUR", null, 9, null, new PersonDto("eva", "Eva"))] };
        var cut = RenderExpenses();
        Assert.DoesNotContain("Eva", cut.Find("select[aria-label='Quem pagou']").TextContent);

        cut.Find("button[aria-label='Mudar Táxi']").Click();
        Assert.Contains("Eva", cut.Find("select[aria-label='Quem pagou']").TextContent);

        cut.Find("button[aria-label='Apagar Táxi']").Click();
        Assert.Empty(_api.Money.Expenses);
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
