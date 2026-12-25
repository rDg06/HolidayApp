using Triply.Web.Client.Pages;
using Triply.Web.Client.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Triply.UnitTests;

/// <summary>Página "As minhas viagens": os números de cada viagem.</summary>
public sealed class VacationsTests : BunitContext
{
    public VacationsTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICalendarApi>(new FakeApi(Guid.NewGuid()));
    }

    [Fact]
    public void Card_shows_the_total_days_and_the_places()
    {
        var cut = Render<Vacations>();
        cut.WaitForElement(".vacation-stats");

        var stats = cut.FindAll(".vacation-stats > div")
            .ToDictionary(d => d.QuerySelector("dt")!.TextContent.Trim(), d => d.QuerySelector("dd")!.TextContent.Trim());

        Assert.StartsWith("5", stats["Dias"]);
        Assert.Contains("4 úteis", stats["Dias"]);
        Assert.StartsWith("3", stats["Locais"]);
        Assert.Contains("1 visitado", stats["Locais"]);
    }
}
