using Microsoft.AspNetCore.Components.Routing;

namespace Triply.Web.Client.Layout;

/// <summary>Uma área da aplicação na navegação: endereço, nome e ícone (caminho SVG 24×24, só contorno).</summary>
public sealed record NavItem(string Href, string Label, string IconPath, NavLinkMatch Match = NavLinkMatch.Prefix);

/// <summary>As áreas da aplicação, pela ordem em que aparecem na barra lateral e na barra inferior.</summary>
public static class NavItems
{
    public static readonly NavItem Feed = new("feed", "Feed",
        "M4 5h16M4 12h16M4 19h10");

    public static readonly NavItem Explore = new("explore", "Explorar",
        "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Zm3.5-12.5-2 5-5 2 2-5 5-2Z");

    public static readonly NavItem Trips = new("trips", "Viagens",
        "M3 7h18v12H3zM8 7V5h8v2M3 12h18");

    public static readonly NavItem Map = new("map", "Mapa",
        "M9 4 3 6v14l6-2 6 2 6-2V4l-6 2-6-2Zm0 0v14m6-12v14");

    public static readonly NavItem Calendar = new("calendar", "Calendário",
        "M4 6h16v14H4zM4 10h16M8 3v4m8-4v4");

    public static readonly NavItem Profile = new("settings", "Perfil",
        "M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8Zm-8 8.5c1.2-3.6 4.3-5.5 8-5.5s6.8 1.9 8 5.5");

    /// <summary>Barra lateral (computador): todas as áreas.</summary>
    public static IReadOnlyList<NavItem> Sidebar { get; } = [Feed, Explore, Trips, Map, Calendar];

    /// <summary>Barra inferior (telemóvel): cinco botões, para usar com uma mão.</summary>
    public static IReadOnlyList<NavItem> Bottom { get; } = [Feed, Explore, Trips, Map, Profile];
}
