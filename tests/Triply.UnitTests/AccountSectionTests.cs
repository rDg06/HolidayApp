using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Triply.Web.Client.Components;
using Triply.Web.Client.Services;

namespace Triply.UnitTests;

/// <summary>A secção do perfil na página "Perfil e definições".</summary>
public sealed class AccountSectionTests : BunitContext
{
    private readonly FakeApi _api = new(Guid.NewGuid());

    public AccountSectionTests() => Services.AddSingleton<ICalendarApi>(_api);

    [Fact]
    public void Not_shown_without_an_account()
    {
        var cut = Render<AccountSection>();

        Assert.Empty(cut.FindAll(".account"));
    }

    [Fact]
    public void Shows_who_is_signed_in_and_the_link_to_download_the_data()
    {
        _api.Me = new AccountDto("Ana", "ana@example.com");

        var cut = Render<AccountSection>();

        Assert.Equal("Ana", cut.Find("input[aria-label='Nome']").GetAttribute("value"));
        Assert.Contains("ana@example.com", cut.Find(".account-email").TextContent);
        Assert.True(cut.Find("a[href='api/me/export']").HasAttribute("download"));
    }

    [Fact]
    public void Delete_only_after_typing_the_email()
    {
        _api.Me = new AccountDto("Ana", "ana@example.com");
        var cut = Render<AccountSection>();

        cut.FindAll("button").First(b => b.TextContent == "Apagar a minha conta").Click();
        var confirm = cut.FindAll("button").First(b => b.TextContent.Contains("Apagar tudo"));
        Assert.True(confirm.HasAttribute("disabled"));

        cut.Find(".account-delete input").Input("ANA@example.com ");
        cut.FindAll("button").First(b => b.TextContent.Contains("Apagar tudo")).Click();

        Assert.True(_api.MeDeleted);
        Assert.Equal(Services.GetRequiredService<NavigationManager>().BaseUri, Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public void Change_the_name()
    {
        _api.Me = new AccountDto("Ana", "ana@example.com");
        var cut = Render<AccountSection>();
        var save = () => cut.FindAll("button").First(b => b.TextContent.Contains("Guardar nome"));
        Assert.True(save().HasAttribute("disabled")); // nada mudou

        cut.Find("input[aria-label='Nome']").Input(" Ana Maria ");
        cut.Find(".account-name").Submit();

        Assert.Equal("Ana Maria", _api.Me!.Name);
        Assert.Contains("Guardado", cut.Find(".account-name").TextContent);
    }

    [Fact]
    public void Changing_the_password_opens_the_server_page_that_renews_the_session()
    {
        _api.Me = new AccountDto("Ana", "ana@example.com");
        var cut = Render<AccountSection>();

        var link = cut.FindAll("a").Single(a => a.TextContent == "Mudar password");

        Assert.Equal("account/password", link.GetAttribute("href"));
    }

    [Fact]
    public void Bio_and_country_can_be_changed_and_cleared()
    {
        _api.Me = new AccountDto("Ana", "ana@example.com", "ana", Bio: "Antiga", CountryCode: "PT");
        var cut = Render<AccountSection>();
        Assert.True(cut.Find(".profile-editor button").HasAttribute("disabled"));

        cut.Find("textarea[aria-label='Sobre mim']").Input(" Ilhas e comboios ");
        cut.Find("select[aria-label='País']").Change("");
        cut.Find(".profile-editor").Submit();

        Assert.Equal(("Ilhas e comboios", null), (_api.Me.Bio, _api.Me.CountryCode));
        Assert.Contains("Guardado", cut.Find(".profile-editor").TextContent);
    }

    [Fact]
    public void An_unconfirmed_email_shows_a_notice_that_sends_another_link()
    {
        _api.Me = new AccountDto("Ana", "ana@example.com", "ana", EmailConfirmed: false);
        var cut = Render<AccountSection>();

        cut.Find(".confirm-email button").Click();

        Assert.Equal(1, _api.ConfirmationEmails);
        Assert.Contains("Enviado", cut.Find(".confirm-email").TextContent);
    }

    [Fact]
    public void A_confirmed_email_shows_no_notice()
    {
        _api.Me = new AccountDto("Ana", "ana@example.com");

        Assert.Empty(Render<AccountSection>().FindAll(".confirm-email"));
    }

    [Fact]
    public void Sign_out_posts_to_the_servers_logout_page()
    {
        _api.Me = new AccountDto("Ana", "ana@example.com");
        var cut = Render<AccountSection>();

        var button = cut.FindAll("button").First(b => b.TextContent == "Terminar sessão");
        var form = button.Closest("form")!;

        Assert.Equal("submit", button.GetAttribute("type"));
        Assert.Equal(("post", "logout"), (form.GetAttribute("method"), form.GetAttribute("action")));
    }
}
