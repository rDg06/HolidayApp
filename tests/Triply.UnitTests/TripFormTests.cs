using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Triply.Web.Client.Formatting;
using Triply.Web.Client.Pages;
using Triply.Web.Client.Services;

namespace Triply.UnitTests;

/// <summary>Criar uma viagem e mudar os dados dela.</summary>
public sealed class TripFormTests : BunitContext
{
    private static readonly Guid TripId = Guid.NewGuid();
    private readonly FakeApi _api = new(TripId);

    public TripFormTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./js/plan-map.js").Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICalendarApi>(_api);
    }

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private IRenderedComponent<VacationPlanner> OpenDetails()
    {
        var cut = Render<VacationPlanner>(p => p.Add(x => x.Id, TripId));
        cut.WaitForElement("[aria-controls=trip-details]").Click();
        return cut;
    }

    [Fact]
    public void Creates_a_trip_and_opens_the_planner()
    {
        var cut = Render<NewTrip>();
        cut.Find("[aria-label=Título]").Input("Verão");
        cut.Find("[aria-label=De]").Change("2027-08-02");
        cut.Find("[aria-label=Até]").Change("2027-08-06");
        cut.Find("[aria-label=Destino]").Input("Tóquio");
        cut.Find("[aria-label=País]").Change("JP");
        cut.Find("[aria-label=Moeda]").Change("JPY");
        cut.Find("form").Submit();

        Assert.Equal(new SaveTripRequest("Verão", new(2027, 8, 2), new(2027, 8, 6), "Tóquio", "JP", "JPY"), _api.LastTrip);
        Assert.EndsWith($"trips/{TripId}/edit?from=trips", Navigation.Uri);
    }

    [Fact]
    public void A_trip_without_a_title_is_not_sent()
    {
        var cut = Render<NewTrip>();
        cut.Find("form").Submit();

        Assert.Contains("O título é obrigatório", cut.Find(".form-errors").TextContent);
        Assert.Null(_api.LastTrip);
    }

    [Fact]
    public void Changing_the_details_updates_the_planner()
    {
        var cut = OpenDetails();
        cut.Find("[aria-label=Destino]").Input("Milão");
        cut.Find("[aria-label=Moeda]").Change("USD");
        Assert.Contains("não são convertidos", cut.Find(".trip-form [role=status]").TextContent);
        cut.Find(".trip-form").Submit();

        cut.WaitForAssertion(() => Assert.Contains("Milão, Itália", cut.Find(".plan-title").TextContent));
        Assert.Empty(cut.FindAll(".trip-form"));
        Assert.Equal(0, _api.LastTrip!.Version);
        cut.FindAll("[role=tab]").First(t => t.TextContent.Contains("Orçamento")).Click();
        Assert.Contains("US$", cut.Find(".plan-grid").TextContent);
        Assert.DoesNotContain("€", cut.Find(".plan-grid").InnerHtml);
    }

    [Fact]
    public void Someone_who_can_edit_cannot_change_the_title_dates_or_delete()
    {
        _api.Trip = _api.Trip with { Role = TripRole.Editor };
        _api.Sharing = _api.Sharing with { MyRole = TripRole.Editor };
        var cut = OpenDetails();

        Assert.True(cut.Find("[aria-label=Título]").HasAttribute("disabled"));
        Assert.True(cut.Find("[aria-label=De]").HasAttribute("disabled"));
        Assert.False(cut.Find("[aria-label=Destino]").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll(".trip-form .btn.danger"));
    }

    [Fact]
    public void Deleting_asks_to_confirm_and_goes_back_to_the_trips()
    {
        var cut = OpenDetails();
        cut.Find(".trip-form .btn.danger").Click();
        Assert.False(_api.TripDeleted);

        cut.Find(".trip-form .btn.danger").Click();
        Assert.True(_api.TripDeleted);
        Assert.EndsWith("/trips", Navigation.Uri);
    }

    [Theory]
    [InlineData("Roma", "IT", "Roma, Itália")]
    [InlineData("Sul de Itália", "IT", "Sul de Itália")]
    [InlineData(null, "IT", "Itália")]
    [InlineData("Roma", null, "Roma")]
    [InlineData(" ", null, null)]
    public void Shows_the_destination_and_the_country(string? destination, string? country, string? expected) =>
        Assert.Equal(expected, Display.Place(destination, country));

    [Theory]
    [InlineData("EUR", "€")]
    [InlineData("USD", "US$")]
    [InlineData("CHF", "CHF")]
    public void Shows_amounts_in_the_currency_of_the_trip(string currency, string symbol) =>
        Assert.EndsWith(symbol, Display.Money(12.5m, currency));
}
