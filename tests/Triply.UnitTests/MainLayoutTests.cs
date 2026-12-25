using Triply.Web.Client.Layout;

namespace Triply.UnitTests;

/// <summary>O layout: navegação (barra lateral e barra inferior) e terminar sessão.</summary>
public sealed class MainLayoutTests : BunitContext
{
    [Fact]
    public void Sign_out_buttons_post_to_the_servers_logout_page()
    {
        var cut = Render<MainLayout>();

        var buttons = cut.FindAll("button[aria-label='Terminar sessão']");

        Assert.Equal(2, buttons.Count); // barra lateral (computador) e barra superior (telemóvel)
        Assert.All(buttons, button =>
        {
            var form = button.Closest("form")!;
            Assert.Equal("submit", button.GetAttribute("type"));
            Assert.Equal(("post", "logout"), (form.GetAttribute("method"), form.GetAttribute("action")));
        });
    }

    [Fact]
    public void Bottom_navigation_has_the_five_main_areas()
    {
        var cut = Render<MainLayout>();

        var labels = cut.FindAll(".bottom-nav a").Select(a => a.TextContent.Trim()).ToList();

        Assert.Equal(["Feed", "Explorar", "Viagens", "Mapa", "Perfil"], labels);
    }

    [Fact]
    public void Sidebar_links_go_to_the_spec_routes()
    {
        var cut = Render<MainLayout>();

        var hrefs = cut.FindAll(".sidebar-nav a").Select(a => a.GetAttribute("href")).ToList();

        Assert.Equal(["feed", "explore", "trips", "map", "calendar"], hrefs);
    }
}
