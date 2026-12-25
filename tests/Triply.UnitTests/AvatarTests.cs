using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Triply.Application.Validation;
using Triply.Web.Client.Components;
using Triply.Web.Client.Components.Shared;
using Triply.Web.Client.Services;

namespace Triply.UnitTests;

/// <summary>A fotografia de perfil: mostrar, escolher e tirar.</summary>
public sealed class AvatarTests : BunitContext
{
    private readonly FakeApi _api = new(Guid.NewGuid());

    public AvatarTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICalendarApi>(_api);
        _api.Me = new AccountDto("Ana", "ana@example.com", "ana");
    }

    private static void Choose(IRenderedComponent<AccountSection> cut, byte[] file) =>
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(file, "eu.jpg", contentType: "image/jpeg"));

    [Fact]
    public void Shows_the_photo_or_the_initial()
    {
        var with = Render<UserAvatar>(p => p.Add(x => x.Name, "Ana").Add(x => x.Url, "/a.webp"));
        var without = Render<UserAvatar>(p => p.Add(x => x.Name, "Ana").Add(x => x.Url, null));

        Assert.Equal("/a.webp", with.Find("img").GetAttribute("src"));
        Assert.Equal("A", without.Find(".avatar").TextContent.Trim());
        Assert.Empty(without.FindAll("img"));
    }

    [Fact]
    public void Choosing_a_photo_saves_it_and_it_can_be_removed()
    {
        var cut = Render<AccountSection>();
        Assert.DoesNotContain("Tirar fotografia", cut.Markup);

        Choose(cut, [1, 2, 3]);

        cut.WaitForAssertion(() => Assert.Equal("/api/files/avatars/new.webp", cut.Find(".avatar img").GetAttribute("src")));
        Assert.Equal([1, 2, 3], _api.UploadedAvatar);

        cut.FindAll("button").First(b => b.TextContent == "Tirar fotografia").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".avatar img")));
    }

    [Fact]
    public void Says_why_a_photo_was_refused_and_allows_another_try()
    {
        var cut = Render<AccountSection>();
        _api.AvatarError = "Não conseguimos ler esta imagem.";
        Choose(cut, [1]);
        cut.WaitForAssertion(() => Assert.Equal(_api.AvatarError, cut.Find(".avatar-editor .form-errors").TextContent));

        _api.AvatarError = null;
        Choose(cut, [2]);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".avatar img")));
        Assert.Empty(cut.FindAll(".avatar-editor .form-errors"));
    }

    [Fact]
    public void Too_large_files_are_not_sent()
    {
        var cut = Render<AccountSection>();

        Choose(cut, new byte[AvatarRules.MaxBytes + 1]);

        cut.WaitForAssertion(() => Assert.Equal(AvatarRules.TooLarge, cut.Find(".avatar-editor .form-errors").TextContent));
        Assert.Null(_api.UploadedAvatar);
    }
}
