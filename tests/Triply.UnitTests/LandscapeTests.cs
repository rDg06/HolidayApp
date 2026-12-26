using Triply.Application;

namespace Triply.UnitTests;

/// <summary>A paisagem e o nome que aparecem no cartaz de uma viagem sem fotografia.</summary>
public sealed class LandscapeTests
{
    [Theory]
    [InlineData("Açores", "PT", Landscape.Island)] // o destino vale mais do que o país
    [InlineData("Lagos, Algarve", "PT", Landscape.Beach)]
    [InlineData("LISBOA e Sintra", "PT", Landscape.City)]
    [InlineData("Porto Santo", "PT", Landscape.Island)] // não é o Porto
    [InlineData("Serra da Estrela", null, Landscape.Mountain)]
    [InlineData("Uma aldeia qualquer", "NO", Landscape.Snow)]
    [InlineData("Roma, Itália", null, Landscape.City)]
    [InlineData("Bergen, Noruega", null, Landscape.Snow)] // o país está escrito no destino
    [InlineData(null, "MA", Landscape.Desert)]
    [InlineData(null, "IE", Landscape.Countryside)]
    [InlineData(null, null, Landscape.Countryside)]
    public void Picks_the_landscape_from_the_destination_and_then_the_country(string? destination, string? country, Landscape expected) =>
        Assert.Equal(expected, Landscapes.For(null, destination, country));

    [Fact]
    public void The_chosen_landscape_always_wins() =>
        Assert.Equal(Landscape.Forest, Landscapes.For(Landscape.Forest, "Açores", "PT"));

    [Theory]
    [InlineData("Lagos, Algarve", "PT", "Lagos")]
    [InlineData(" ", "IT", "Itália")]
    [InlineData(null, null, "Fim de ano")]
    public void The_poster_names_the_first_place(string? destination, string? country, string expected) =>
        Assert.Equal(expected, Landscapes.PosterName(destination, country, "Fim de ano"));

    [Fact]
    public void Every_landscape_has_its_own_drawing()
    {
        Assert.Equal(Enum.GetValues<Landscape>().Order(), Landscapes.All.Select(l => l.Landscape).Order());
        Assert.Equal(Landscapes.All.Count, Landscapes.All.Select(l => l.File).Distinct().Count());
    }
}
