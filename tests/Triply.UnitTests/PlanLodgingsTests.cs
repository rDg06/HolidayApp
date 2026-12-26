using Triply.Web.Client.Components;

namespace Triply.UnitTests;

public sealed class PlanLodgingsTests : BunitContext
{
    private static DateOnly Nov(int day) => new(2026, 11, day);

    private IRenderedComponent<PlanLodgings> RenderLodgings(List<PlanPlaceDto> places, Action<PlanPlaceDto>? onPutOnMap = null) =>
        Render<PlanLodgings>(p => p
            .Add(x => x.Places, places)
            .Add(x => x.TripStart, Nov(2))
            .Add(x => x.TripEnd, Nov(6))
            .Add(x => x.OnPutOnMap, onPutOnMap ?? (_ => { })));

    [Fact]
    public void Put_on_map_only_shows_on_lodgings_not_on_the_map_yet()
    {
        PlanPlaceDto? clicked = null;
        var places = new List<PlanPlaceDto>
        {
            new() { Name = "Coliseu" },
            new() { Name = "Hotel Roma", IsLodging = true, Latitude = 41.9, Longitude = 12.49 },
            new() { Name = "Hotel Paris", IsLodging = true },
        };

        var cut = RenderLodgings(places, l => clicked = l);

        Assert.Equal(2, cut.FindAll(".lodging-row").Count); // as visitas não aparecem aqui
        Assert.Single(cut.FindAll(".put-on-map")).Click();
        Assert.Same(places[2], clicked);
    }

    [Fact]
    public void A_new_lodging_starts_when_the_last_one_ends()
    {
        var places = new List<PlanPlaceDto> { new() { Name = "Hotel Roma", IsLodging = true, Date = Nov(2), EndDate = Nov(4) } };
        var cut = RenderLodgings(places);

        cut.FindAll("button").First(b => b.TextContent.Contains("+ Alojamento")).Click();

        Assert.Equal((true, Nov(4), Nov(6)), (places[1].IsLodging, places[1].Date, places[1].EndDate));
    }

    [Fact]
    public void The_check_out_is_never_before_the_check_in()
    {
        var places = new List<PlanPlaceDto> { new() { Name = "Hotel Roma", IsLodging = true, Date = Nov(2), EndDate = Nov(3) } };
        var cut = RenderLodgings(places);

        cut.Find("select[aria-label='Check-in']").Change("2026-11-05");
        Assert.Equal((Nov(5), Nov(5)), (places[0].Date, places[0].EndDate));

        cut.Find("select[aria-label='Check-in']").Change("");
        Assert.Equal((null, null), (places[0].Date, places[0].EndDate));
    }
}
