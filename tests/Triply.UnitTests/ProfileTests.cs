using Microsoft.Extensions.DependencyInjection;
using Triply.Application.Validation;
using Triply.Web.Client.Pages;
using Triply.Web.Client.Services;

namespace Triply.UnitTests;

/// <summary>A página de perfil: quem é a pessoa e as viagens públicas dela.</summary>
public sealed class ProfileTests : BunitContext
{
    private readonly FakeApi _api = new(Guid.NewGuid());

    public ProfileTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./js/plan-map.js").Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICalendarApi>(_api);
        _api.Profiles["rui"] = new("rui", "Rui", "Montanha\nou praia", "PT", new(2026, 12, 25), 1, false);
        _api.Profiles["ana"] = new("ana", "Ana", null, null, new(2026, 11, 1), 0, true);
        _api.FeedTrips.Add(Trip("Açores", "rui"));
        _api.FeedTrips.Add(Trip("Roma", "eva"));
    }

    private static FeedTripDto Trip(string title, string owner) => new(Guid.NewGuid(), title, new(2027, 6, 1), new(2027, 6, 8), null,
        new PersonDto(owner, owner), false, DateTime.UtcNow, [], 0, false, 0, []);

    [Fact]
    public void Shows_the_person_and_only_their_trips()
    {
        var cut = Render<Profile>(p => p.Add(x => x.Username, "rui"));

        var card = cut.WaitForElement(".profile-card").TextContent;
        Assert.Contains("Rui", card);
        Assert.Contains("Portugal", card);
        Assert.Contains("1 viagem pública", card);
        Assert.Contains("dezembro de 2026", card);
        Assert.Equal("Montanha\nou praia", cut.Find(".profile-bio").TextContent);
        Assert.Equal(["Açores"], cut.FindAll(".post-title").Select(t => t.TextContent));
        Assert.Empty(cut.FindAll("a[href='settings']"));
    }

    [Fact]
    public void Going_from_one_profile_to_another_changes_everything()
    {
        var cut = Render<Profile>(p => p.Add(x => x.Username, "rui"));

        cut.Render(p => p.Add(x => x.Username, "ana"));

        Assert.Equal("Ana", cut.Find("h1").TextContent);
        Assert.Empty(cut.FindAll(".post-title"));
        Assert.NotNull(cut.Find("a[href='settings']")); // o meu perfil: posso editar
    }

    [Fact]
    public void Unknown_people_get_a_friendly_message()
    {
        var cut = Render<Profile>(p => p.Add(x => x.Username, "nobody"));

        Assert.Contains("Não encontrámos este perfil", cut.Find(".empty-state").TextContent);
    }

    [Theory]
    [InlineData(null, null, 0)]
    [InlineData("Olá", "PT", 0)]
    [InlineData("Olá", "XX", 1)]
    [InlineData("Olá", "pt", 1)]
    public void Validates_the_country(string? bio, string? country, int errors) =>
        Assert.Equal(errors, AccountValidator.ValidateProfile(bio, country).Count);

    [Fact]
    public void Validates_the_length_of_the_bio() =>
        Assert.Single(AccountValidator.ValidateProfile(new string('a', AccountValidator.BioMaxLength + 1), null));
}
