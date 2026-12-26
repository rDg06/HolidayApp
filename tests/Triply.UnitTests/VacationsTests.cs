using Triply.Web.Client.Pages;
using Triply.Web.Client.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Triply.UnitTests;

/// <summary>Página "As minhas viagens": os números de cada viagem.</summary>
public sealed class VacationsTests : BunitContext
{
    private readonly FakeApi _api = new(Guid.NewGuid());

    public VacationsTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICalendarApi>(_api);
    }

    [Fact]
    public void Card_shows_the_total_days_and_the_places()
    {
        var card = Render<Vacations>().WaitForElement(".vacation-card");

        Assert.Contains("5 dias, 4 úteis", card.TextContent);
        Assert.Contains("3 locais, 1 visitado", card.TextContent);
    }

    [Fact]
    public void The_next_trip_counts_the_days_to_go()
    {
        var start = DateOnly.FromDateTime(DateTime.Today).AddDays(68);
        _api.MoreVacations.Add(new VacationSummaryDto(Guid.NewGuid(), "Verão", start, start.AddDays(4), 5, "Faial", 0, 0, 0, 0, 0, 0, 0,
            Landscape: Landscape.Island));

        var next = Render<Vacations>().WaitForElement(".vacation-card.next");

        Assert.Equal("68", next.QuerySelector(".countdown strong")!.TextContent);
        Assert.Equal("Faial", next.QuerySelector(".poster-name")!.TextContent);
        Assert.Equal("posters/island.svg", next.QuerySelector(".poster img")!.GetAttribute("src"));
    }
}
