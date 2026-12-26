using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Triply.Application.Validation;
using Triply.Web.Client.Components;
using Triply.Web.Client.Pages;
using Triply.Web.Client.Services;

namespace Triply.UnitTests;

/// <summary>A fotografia de capa: escolher, tirar e mostrar.</summary>
public sealed class TripCoverTests : BunitContext
{
    private static readonly Guid TripId = Guid.NewGuid();
    private static readonly CoverDto Cover = new("/capa.webp", "/capa-s.webp");
    private readonly FakeApi _api = new(TripId);

    public TripCoverTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./js/plan-map.js").Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICalendarApi>(_api);
    }

    private IRenderedComponent<VacationPlanner> OpenDetails()
    {
        var cut = Render<VacationPlanner>(p => p.Add(x => x.Id, TripId));
        cut.WaitForElement("[aria-controls=trip-details]").Click();
        return cut;
    }

    private static void Choose(IRenderedComponent<VacationPlanner> cut, byte[] file) =>
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(file, "capa.jpg", contentType: "image/jpeg"));

    [Fact]
    public void Choosing_and_removing_the_cover_keeps_the_unsaved_details()
    {
        var cut = OpenDetails();
        cut.Find("[aria-label=Destino]").Input("Florença");

        Choose(cut, [1, 2, 3]);

        cut.WaitForAssertion(() => Assert.Equal("/capa.webp", cut.Find(".trip-cover img").GetAttribute("src")));
        Assert.Equal([1, 2, 3], _api.UploadedCover);
        Assert.Equal("Florença", cut.Find("[aria-label=Destino]").GetAttribute("value"));

        cut.FindAll("button").First(b => b.TextContent == "Tirar fotografia").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".trip-cover img")));

        cut.Find(".trip-form").Submit();
        Assert.Equal("Florença", _api.LastTrip!.Destination);
    }

    [Fact]
    public void Says_why_a_photo_was_refused()
    {
        var cut = OpenDetails();
        _api.CoverError = "Não conseguimos ler esta imagem.";
        Choose(cut, [1]);
        cut.WaitForAssertion(() => Assert.Equal(_api.CoverError, cut.Find(".trip-cover .form-errors").TextContent));
    }

    [Fact]
    public void Too_large_files_are_not_sent()
    {
        var cut = OpenDetails();
        Choose(cut, new byte[PostRules.MaxPhotoBytes + 1]);
        cut.WaitForAssertion(() => Assert.Equal(PostRules.PhotoTooLarge, cut.Find(".trip-cover .form-errors").TextContent));
        Assert.Null(_api.UploadedCover);
    }

    [Fact]
    public void Shows_on_the_summary_and_on_the_cards()
    {
        _api.Trip = _api.Trip with { Cover = Cover };
        var summary = Render<VacationShare>(p => p.Add(x => x.Id, TripId));
        Assert.Equal(Cover.Url, summary.WaitForElement(".share-cover").GetAttribute("src"));

        _api.MoreVacations.Add(new VacationSummaryDto(Guid.NewGuid(), "Porto", new(2026, 12, 1), new(2026, 12, 3), 3, null, 0, 0, 0, 0, 0, 0, 0, Cover: Cover));
        var list = Render<Vacations>();
        Assert.Equal(Cover.ThumbnailUrl, list.WaitForElement(".vacation-cover").GetAttribute("src")); // só esta tem capa
    }

    [Fact]
    public void On_the_feed_the_cover_takes_the_place_of_the_map()
    {
        var trip = new FeedTripDto(Guid.NewGuid(), "Açores", new(2026, 6, 1), new(2026, 6, 8), null, new PersonDto("rui", "Rui"), false, DateTime.UtcNow,
            [new PlanPlaceDto { Name = "Sete Cidades", Latitude = 37.86, Longitude = -25.79 }], 0, false, 0, []);

        Assert.NotEmpty(Render<FeedPost>(p => p.Add(x => x.Trip, trip)).FindAll(".post-map"));

        var cut = Render<FeedPost>(p => p.Add(x => x.Trip, trip with { Cover = Cover }));
        Assert.Equal(Cover.Url, cut.Find(".post-cover").GetAttribute("src"));
        Assert.Empty(cut.FindAll(".post-map"));
    }
}
