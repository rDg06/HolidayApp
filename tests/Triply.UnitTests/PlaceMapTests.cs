using Triply.Web.Client.Components;
using Triply.Web.Client.Services;

namespace Triply.UnitTests;

/// <summary>Places map: day filter, lodgings, order and route (the map itself is JavaScript and is left out).</summary>
public sealed class PlaceMapTests : BunitContext
{
    private static readonly DateOnly TripStart = new(2026, 11, 2);
    private static readonly DateOnly TripEnd = new(2026, 11, 6);
    private static DateOnly Nov(int day) => new(2026, 11, day);

    public PlaceMapTests()
    {
        // Leaflet does not run in tests: JavaScript calls return empty values
        JSInterop.Mode = JSRuntimeMode.Loose;
        _module = JSInterop.SetupModule("./js/plan-map.js");
        _module.Mode = JSRuntimeMode.Loose;
        Routing.ClearCache();
    }

    private readonly BunitJSModuleInterop _module;

    private IRenderedComponent<PlaceMap> RenderMap(List<PlanPlaceDto> places, DateOnly? today = null) =>
        Render<PlaceMap>(p => p
            .Add(x => x.Places, places)
            .Add(x => x.TripStart, TripStart)
            .Add(x => x.TripEnd, TripEnd)
            .Add(x => x.Today, today ?? new DateOnly(2026, 1, 1)));

    private static List<string> Names(IRenderedComponent<PlaceMap> cut) =>
        cut.FindAll("input[aria-label='Nome do local']").Select(i => i.GetAttribute("value") ?? "").ToList();

    private static void ClickChip(IRenderedComponent<PlaceMap> cut, string text) =>
        cut.FindAll(".chip").First(c => c.TextContent.Contains(text)).Click();

    /// <summary>Opens a place's kind menu and picks an option.</summary>
    private static void ChooseKind(IRenderedComponent<PlaceMap> cut, string place, string option)
    {
        cut.Find($"button[aria-label^='Tipo de {place}:']").Click();
        cut.FindAll(".kind-option").First(o => o.TextContent.Contains(option)).Click();
    }

    private static List<PlanPlaceDto> Trip() =>
    [
        new() { Name = "Hotel Roma", IsLodging = true, Date = Nov(2), EndDate = Nov(4), Latitude = 41.9, Longitude = 12.49 },
        new() { Name = "Colosseum", Date = Nov(3), Latitude = 41.8902, Longitude = 12.4922 },
        new() { Name = "Pantheon", Date = Nov(3), Latitude = 41.8986, Longitude = 12.4769 },
        new() { Name = "Hotel Paris", IsLodging = true, Date = Nov(4), EndDate = Nov(6), Latitude = 48.86, Longitude = 2.35 },
        new() { Name = "Eiffel Tower", Date = Nov(5), Latitude = 48.8584, Longitude = 2.2945 },
        new() { Name = "Louvre" },
    ];

    [Fact]
    public void All_shows_everything()
    {
        var cut = RenderMap(Trip());

        Assert.Equal(["Hotel Roma", "Colosseum", "Pantheon", "Hotel Paris", "Eiffel Tower", "Louvre"], Names(cut));
    }

    [Fact]
    public void A_day_shows_that_days_places_and_that_nights_lodging()
    {
        var cut = RenderMap(Trip());

        ClickChip(cut, "ter, 3 nov");
        Assert.Equal(["Hotel Roma", "Colosseum", "Pantheon"], Names(cut));

        // Moving day: both lodgings
        ClickChip(cut, "qua, 4 nov");
        Assert.Equal(["Hotel Roma", "Hotel Paris"], Names(cut));

        ClickChip(cut, "Sem dia");
        Assert.Equal(["Louvre"], Names(cut));
    }

    [Fact]
    public void During_the_trip_it_opens_on_today()
    {
        var cut = RenderMap(Trip(), today: Nov(5));

        Assert.Equal(["Hotel Paris", "Eiffel Tower"], Names(cut));
        var today = cut.Find(".chip[aria-pressed='true']");
        Assert.Contains("Hoje", today.TextContent);
    }

    [Fact]
    public void Days_route_leaves_the_lodging_and_shows_the_distances()
    {
        var cut = RenderMap(Trip());

        ClickChip(cut, "ter, 3 nov");

        Assert.Contains("Percurso do dia", cut.Find(".route-total").TextContent);
        var legs = cut.FindAll(".leg").Select(l => l.TextContent).ToList();
        Assert.Equal(2, legs.Count);
        Assert.Contains("desde Hotel Roma", legs[0]);
        Assert.Contains("desde Colosseum", legs[1]);
    }

    [Fact]
    public async Task Dragging_changes_the_order_and_the_numbers()
    {
        var places = Trip();
        var cut = RenderMap(places);
        ClickChip(cut, "ter, 3 nov");

        // Colosseum (position 1) dropped after the Pantheon (position 2)
        await cut.InvokeAsync(() => cut.Instance.OnReorder(1, 2, after: true));

        Assert.Equal(["Hotel Roma", "Pantheon", "Colosseum"], Names(cut));
        Assert.Equal("Pantheon", places[1].Name);
        Assert.Equal("1", cut.FindAll(".place-item")[1].QuerySelector(".place-number")!.TextContent.Trim());
    }

    [Fact]
    public async Task Dragging_before_a_place_elsewhere_in_the_list()
    {
        var places = Trip();
        var cut = RenderMap(places);

        // Louvre (last) dropped before the Colosseum
        await cut.InvokeAsync(() => cut.Instance.OnReorder(5, 1, after: false));

        Assert.Equal(["Hotel Roma", "Louvre", "Colosseum", "Pantheon", "Hotel Paris", "Eiffel Tower"], places.Select(p => p.Name));
    }

    [Fact]
    public async Task Arrow_keys_on_the_handle_swap_with_the_visible_neighbour()
    {
        var places = Trip();
        var cut = RenderMap(places);
        ClickChip(cut, "ter, 3 nov");

        var moved = await cut.InvokeAsync(() => cut.Instance.OnReorderStep(1, +1));
        var stuck = await cut.InvokeAsync(() => cut.Instance.OnReorderStep(moved, +1)); // already the last one of the day

        Assert.Equal(2, moved);
        Assert.Equal(2, stuck);
        Assert.Equal(["Hotel Roma", "Pantheon", "Colosseum"], Names(cut));
    }

    [Fact]
    public void Only_places_to_visit_have_a_drag_handle()
    {
        var cut = RenderMap(Trip());

        Assert.Equal(4, cut.FindAll(".drag-handle").Count);
        Assert.Empty(cut.FindAll("button[aria-label^='Move up']"));
    }

    [Fact]
    public void Turning_into_lodging_lasts_from_the_places_day_to_the_end_of_the_trip()
    {
        var places = Trip();
        var cut = RenderMap(places);

        ChooseKind(cut, "Colosseum", "Alojamento");

        var colosseum = places[1];
        Assert.True(colosseum.IsLodging);
        Assert.Equal((Nov(3), TripEnd), (colosseum.Date, colosseum.EndDate));
    }

    [Fact]
    public void First_day_after_the_last_pushes_the_last()
    {
        var places = Trip();
        var cut = RenderMap(places);

        cut.FindAll("select[aria-label='Primeiro dia no alojamento']")[0].Change("2026-11-05");

        Assert.Equal((Nov(5), Nov(5)), (places[0].Date, places[0].EndDate));
    }

    [Fact]
    public async Task Clicking_the_map_with_a_day_chosen_adds_the_place_on_that_day()
    {
        var places = Trip();
        var cut = RenderMap(places);
        ClickChip(cut, "sex, 6 nov");

        await cut.InvokeAsync(() => cut.Instance.OnMapClick(48.85, 2.34));

        Assert.Equal(Nov(6), places[^1].Date);
        Assert.Equal("Local 4", places[^1].Name); // o número que vai ter no mapa: o alojamento e o que não está no mapa não contam
    }

    [Fact]
    public async Task An_activity_without_a_place_goes_on_the_chosen_day_and_can_be_put_on_the_map()
    {
        var places = Trip();
        var cut = RenderMap(places);
        ClickChip(cut, "ter, 3 nov");

        cut.Find(".add-activity").Click();

        var added = places[^1];
        Assert.Equal((Nov(3), false), (added.Date, added.HasLocation));
        Assert.Equal(2, cut.FindAll(".leg").Count); // não entra no percurso

        // O próximo clique no mapa marca-a, em vez de juntar um local novo
        cut.Find("button[aria-label='Marcar Nova atividade no mapa']").Click();
        await cut.InvokeAsync(() => cut.Instance.OnMapClick(41.88, 12.47));

        Assert.Same(added, places[^1]);
        Assert.Equal((41.88, 12.47), (added.Latitude, added.Longitude));
        Assert.Equal(3, cut.FindAll(".leg").Count);

        // Já está marcada: agora sim, junta outro
        var count = places.Count;
        await cut.InvokeAsync(() => cut.Instance.OnMapClick(41.87, 12.46));
        Assert.Equal(count + 1, places.Count);
    }

    [Fact]
    public async Task Putting_a_lodging_on_the_map_fills_in_the_address_without_the_name()
    {
        _module.Setup<List<PlaceMap.SearchResult>>("search", _ => true)
            .SetResult([new() { Name = "Hotel Trevi", Description = "Hotel Trevi, Via Cavour 1, Roma", Lat = 41.9, Lng = 12.48 }]);
        var hotel = new PlanPlaceDto { Name = "Hotel Trevi", IsLodging = true, Date = Nov(2), EndDate = Nov(3) };
        var cut = RenderMap([hotel]);

        await cut.InvokeAsync(() => cut.Instance.PutOnMapAsync(hotel));
        cut.Find(".search-result").Click();

        Assert.Equal(("Via Cavour 1, Roma", 41.9, 12.48), (hotel.Address, hotel.Latitude, hotel.Longitude));
        Assert.Equal((Nov(2), Nov(3)), (hotel.Date, hotel.EndDate)); // a estadia não muda
    }

    [Fact]
    public void Removing_a_lodging_with_a_booking_asks_first()
    {
        var places = Trip();
        places[0].Reference = "ABC123";
        var cut = RenderMap(places);

        var confirm = JSInterop.Setup<bool>("confirm", _ => true).SetResult(false);
        cut.Find("button[aria-label='Apagar Hotel Roma']").Click();
        Assert.Equal("Hotel Roma", places[0].Name);

        confirm.SetResult(true);
        cut.Find("button[aria-label='Apagar Hotel Roma']").Click();
        cut.Find("button[aria-label='Apagar Hotel Paris']").Click(); // sem reserva: não pergunta
        Assert.DoesNotContain(places, p => p.IsLodging);
        Assert.Equal(2, confirm.Invocations.Count);
    }

    [Fact]
    public void The_end_time_needs_a_start_and_the_time_shows_on_the_list()
    {
        var places = Trip();
        var cut = RenderMap(places);
        cut.Find("button[aria-label='Hora, notas e link de Louvre']").Click();
        Assert.True(cut.Find("input[aria-label='Hora de fim de Louvre']").HasAttribute("disabled"));

        cut.Find("input[aria-label='Hora de início de Louvre']").Change("10:00:00"); // como o Blazor o recebe do browser
        cut.Find("input[aria-label='Hora de fim de Louvre']").Change("12:30:00");
        Assert.Equal((new TimeOnly(10, 0), new TimeOnly(12, 30)), (places[5].StartTime, places[5].EndTime));

        cut.Find("button[aria-label='Hora, notas e link de Louvre']").Click();
        Assert.Equal("10:00–12:30", cut.Find(".place-time").TextContent);

        cut.Find("button[aria-label='Hora, notas e link de Louvre']").Click();
        cut.Find("input[aria-label='Hora de início de Louvre']").Change("");
        Assert.Null(places[5].EndTime);
    }

    [Fact]
    public void Notes_and_link_open_with_the_pencil()
    {
        var places = Trip();
        var cut = RenderMap(places);

        cut.Find("button[aria-label='Hora, notas e link de Louvre']").Click();
        cut.Find("textarea[aria-label='Notas de Louvre']").Change("Closed on Tuesdays");
        cut.Find("input[aria-label='Link de Louvre']").Change("https://www.louvre.fr");

        Assert.Equal("Closed on Tuesdays", places[5].Notes);
        Assert.Equal("https://www.louvre.fr", cut.Find("a[href='https://www.louvre.fr']").GetAttribute("href"));
    }

    [Fact]
    public void Metro_without_a_day_shows_on_every_day_but_outside_the_route()
    {
        var places = Trip();
        places.Add(new() { Name = "Metro Colosseo", Kind = PlaceKind.Metro, Latitude = 41.891, Longitude = 12.4923 });
        var cut = RenderMap(places);

        ClickChip(cut, "ter, 3 nov");

        Assert.Contains("Metro Colosseo", Names(cut));
        Assert.DoesNotContain(cut.FindAll(".leg"), l => l.TextContent.Contains("Metro Colosseo"));
        Assert.Equal(PlaceKind.Metro, places[^1].Kind);
    }

    [Fact]
    public void Airport_with_a_day_joins_that_days_route()
    {
        var places = Trip();
        places.Insert(1, new() { Name = "Fiumicino", Kind = PlaceKind.Airport, Date = Nov(3), Latitude = 41.8, Longitude = 12.25 });
        var cut = RenderMap(places);

        ClickChip(cut, "ter, 3 nov");

        var legs = cut.FindAll(".leg").Select(l => l.TextContent).ToList();
        Assert.Contains(legs, l => l.Contains("desde Hotel Roma")); // airport right after the hotel
        Assert.Contains(legs, l => l.Contains("desde Fiumicino"));
    }

    [Fact]
    public void Turning_into_a_bus_stop_removes_the_number_and_visited()
    {
        var places = Trip();
        places[2].Visited = true; // Pantheon
        var cut = RenderMap(places);

        ChooseKind(cut, "Pantheon", "Paragem de autocarro");

        var item = cut.FindAll(".place-item")[2];
        Assert.Equal(PlaceKind.Bus, places[2].Kind);
        Assert.False(places[2].Visited);
        Assert.Contains("kind-bus", item.ClassName);
        Assert.Null(item.QuerySelector("input[type=checkbox]"));
        // Eiffel Tower goes from 3 to 2: transport has no number
        Assert.Equal("2", cut.FindAll(".place-item")[4].QuerySelector(".place-number")!.TextContent.Trim());
    }

    [Fact]
    public void No_longer_lodging_removes_the_last_day()
    {
        var places = Trip();
        var cut = RenderMap(places);

        ChooseKind(cut, "Hotel Roma", "Estação de comboio");

        Assert.Equal(PlaceKind.Train, places[0].Kind);
        Assert.Equal(Nov(2), places[0].Date);
        Assert.Null(places[0].EndDate);
    }

    [Fact]
    public void Only_one_kind_menu_open_at_a_time()
    {
        var cut = RenderMap(Trip());

        cut.Find("button[aria-label^='Tipo de Colosseum:']").Click();
        cut.Find("button[aria-label^='Tipo de Pantheon:']").Click();

        var menu = Assert.Single(cut.FindAll(".kind-menu"));
        Assert.Equal("Tipo de Pantheon", menu.GetAttribute("aria-label"));

        // Clicking the same button again closes the menu
        cut.Find("button[aria-label^='Tipo de Pantheon:']").Click();
        Assert.Empty(cut.FindAll(".kind-menu"));
    }

    // ---------- Street route ----------

    /// <summary>Fake route: Hotel → Colosseum (1.2 km, 15 min) → Pantheon (2.1 km, 28 min).</summary>
    private static RouteResult FakeRoute() => new()
    {
        Distance = 3300,
        Duration = 2580,
        Legs = [new RouteLeg { Distance = 1200, Duration = 900 }, new RouteLeg { Distance = 2100, Duration = 1680 }],
        Geometry = [[41.9, 12.49], [41.8902, 12.4922], [41.8986, 12.4769]],
    };

    [Fact]
    public void A_day_shows_the_street_route_with_times()
    {
        _module.Setup<RouteResult?>("route", _ => true).SetResult(FakeRoute());
        var cut = RenderMap(Trip());

        ClickChip(cut, "ter, 3 nov");

        cut.WaitForAssertion(() => Assert.Contains("3,3 km · 43 min a pé", cut.Find(".route-total").TextContent));
        var legs = cut.FindAll(".leg").Select(l => l.TextContent).ToList();
        Assert.Contains("1,2 km · 15 min desde Hotel Roma", legs[0]);
        Assert.Contains("2,1 km · 28 min desde Colosseum", legs[1]);
    }

    [Fact]
    public void Without_the_routing_service_the_straight_line_stays()
    {
        _module.Setup<RouteResult?>("route", _ => true).SetException(new Microsoft.JSInterop.JSException("no internet"));
        var cut = RenderMap(Trip());

        ClickChip(cut, "ter, 3 nov");

        cut.WaitForAssertion(() => Assert.Contains("sem percurso por estrada", cut.Find(".route-total").TextContent));
        Assert.Contains("em linha reta desde Hotel Roma", cut.FindAll(".leg")[0].TextContent);
    }

    [Fact]
    public void Switching_to_car_keeps_the_mode_and_asks_for_the_car_route()
    {
        var route = _module.Setup<RouteResult?>("route", _ => true);
        route.SetResult(FakeRoute());
        RouteMode? chosen = null;
        var cut = Render<PlaceMap>(p => p
            .Add(x => x.Places, Trip())
            .Add(x => x.TripStart, TripStart)
            .Add(x => x.TripEnd, TripEnd)
            .Add(x => x.Today, new DateOnly(2026, 1, 1))
            .Add(x => x.RouteModeChanged, m => chosen = m));
        ClickChip(cut, "ter, 3 nov");

        cut.FindAll(".route-modes .chip").First(c => c.TextContent == "Carro").Click();

        Assert.Equal(RouteMode.Car, chosen);
        cut.WaitForAssertion(() => Assert.Contains(route.Invocations, i => (string?)i.Arguments[1] == "Car"));
        Assert.Contains("de carro", cut.Find(".route-total").TextContent);

    }
}
