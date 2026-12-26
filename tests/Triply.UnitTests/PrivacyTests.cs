using Microsoft.Extensions.DependencyInjection;
using Triply.Web.Client.Components;
using Triply.Web.Client.Pages;
using Triply.Web.Client.Services;

namespace Triply.UnitTests;

/// <summary>As opções de privacidade e o que se vê num perfil privado.</summary>
public sealed class PrivacyTests : BunitContext
{
    private readonly FakeApi _api = new(Guid.NewGuid());

    public PrivacyTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICalendarApi>(_api);
    }

    [Fact]
    public void Shows_the_current_options_and_saves_the_changes()
    {
        _api.Me = new AccountDto("Ana", "ana@example.com", "ana") { Privacy = new(HideFromEmailSearch: true) };
        var cut = Render<AccountSection>();
        var save = () => cut.FindAll("button").First(b => b.TextContent.Contains("Guardar privacidade"));

        Assert.Equal([false, true, false], cut.FindAll(".privacy input").Select(i => i.HasAttribute("checked")));
        Assert.True(save().HasAttribute("disabled"));

        cut.FindAll(".privacy input")[0].Change(true);
        cut.Find(".privacy form").Submit();

        Assert.Equal(new PrivacyDto(true, true, false), _api.Me!.Privacy);
        Assert.Contains("Guardado", cut.Find(".privacy").TextContent);
        Assert.True(save().HasAttribute("disabled"));
    }

    [Fact]
    public void A_hidden_profile_says_so_and_shows_no_trips()
    {
        _api.Profiles["eva"] = new("eva", "Eva", null, null, null, 0, false, IsPrivate: true, IsHidden: true);

        var cut = Render<Profile>(p => p.Add(x => x.Username, "eva"));

        Assert.Contains("Este perfil é privado", cut.Find(".empty-state").TextContent);
        Assert.Empty(cut.FindAll(".profile-facts"));
        Assert.Empty(cut.FindComponents<TripFeed>());
    }

    [Theory]
    [InlineData(TripRole.Owner, "o teu perfil é privado")]
    [InlineData(TripRole.Viewer, "o perfil de Ana é privado")]
    public void A_public_trip_of_a_private_profile_does_not_promise_everyone_sees_it(TripRole role, string expected)
    {
        var sharing = new TripSharingDto(role, true, new PersonDto("ana", "Ana"), []) { OwnerIsPrivate = true };

        var cut = Render<TripSharing>(p => p.Add(x => x.EventId, Guid.NewGuid()).Add(x => x.Sharing, sharing));

        var hint = cut.Find(".sharing-hint").TextContent;
        Assert.Contains(expected, hint);
        Assert.DoesNotContain("qualquer pessoa com conta", hint);
    }
}
