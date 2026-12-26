using Triply.Domain;

namespace Triply.Application;

/// <summary>Como se apresenta uma paisagem: o nome, o desenho e a cor do texto por cima dele.</summary>
/// <param name="File">O desenho, em <c>wwwroot/posters</c>.</param>
/// <param name="DarkText">O céu do desenho é claro: o nome do destino escreve-se a azul-escuro.</param>
public sealed record LandscapeInfo(Landscape Landscape, string Name, string File, bool DarkText);

/// <summary>
/// As paisagens dos cartazes. Uma viagem sem fotografia de capa mostra a que alguém escolheu ou,
/// se ninguém escolheu, a que combina melhor com o destino.
/// </summary>
public static class Landscapes
{
    public static IReadOnlyList<LandscapeInfo> All { get; } =
    [
        new(Landscape.Island, "Ilha", "island.svg", DarkText: true),
        new(Landscape.Mountain, "Montanha", "mountain.svg", DarkText: true),
        new(Landscape.City, "Cidade", "city.svg", DarkText: false),
        new(Landscape.Desert, "Deserto", "desert.svg", DarkText: false),
        new(Landscape.Beach, "Praia", "beach.svg", DarkText: true),
        new(Landscape.Snow, "Neve", "snow.svg", DarkText: false),
        new(Landscape.Forest, "Floresta", "forest.svg", DarkText: false),
        new(Landscape.Countryside, "Campo", "countryside.svg", DarkText: false)
    ];

    /// <summary>Sítios que não têm a cara do país onde ficam (sem acentos e em minúsculas).</summary>
    private static readonly Dictionary<string, Landscape> Places = Map(
        (Landscape.Island, "acores|madeira|porto santo|sao miguel|terceira|faial|pico|funchal|ponta delgada|canarias|tenerife|lanzarote|gran canaria|fuerteventura|maiorca|menorca|ibiza|formentera|baleares|sicilia|sardenha|corsega|capri|havai|bali|zanzibar|fernando de noronha"),
        (Landscape.Mountain, "geres|pireneus|alpes|dolomitas|picos da europa|patagonia|himalaias"),
        (Landscape.City, "lisboa|porto|braga|guimaraes|coimbra|evora|aveiro|madrid|barcelona|sevilha|granada|valencia|bilbau|sao paulo|cidade do mexico|banguecoque|sydney|melbourne|atenas|genebra|zurique|oslo|estocolmo|helsinquia|toronto|montreal|moscovo|sao petersburgo|dubai|abu dhabi|telavive|jerusalem|hanoi|dublin|roma|florenca|veneza|milao|napoles|paris|londres|edimburgo|berlim|munique|amesterdao|bruxelas|viena|praga|budapeste|cracovia|varsovia|copenhaga|istambul|nova iorque|new york|chicago|sao francisco|los angeles|buenos aires|toquio|quioto|osaka|seul|pequim|xangai|singapura|hong kong|macau"),
        (Landscape.Desert, "sara|saara|atacama|marraquexe"),
        (Landscape.Beach, "algarve|costa amalfitana|cancun|miami|riviera francesa"),
        (Landscape.Snow, "laponia|serra nevada|alasca"),
        (Landscape.Forest, "amazonia|sintra"),
        (Landscape.Countryside, "alentejo|douro|toscana|provenca|minho|normandia|escocia"));

    /// <summary>A paisagem de cada país. Os que não estão aqui ficam com o campo.</summary>
    private static readonly Dictionary<string, Landscape> ByCountry = new Dictionary<Landscape, string>
    {
        [Landscape.Island] = "CV MV MU SC BS BB CU JM DO HT MT CY FJ ID PH ST TT LK KM MG AG DM GD KN LC VC WS TO TV VU KI MH FM NR PW SB TL GR",
        [Landscape.Mountain] = "CH AT AD NP PE BO CL EC CO GE AM AZ SI LI BT KG TJ ME MK AL BG BA LS RW XK AF",
        [Landscape.City] = "IT FR DE GB BE NL US JP KR KP CN SG CZ HU PL RO RS LU MC SM VA TR AR DK LT LV EE BY UA MD HK MO TW",
        [Landscape.Desert] = "MA DZ TN LY EG SD SA AE QA KW BH OM YE JO IQ IR SY IL PS LB NE ML MR TD NA MN TM UZ KZ PK DJ SO ER BF",
        [Landscape.Beach] = "PT BR ES MX TH HR AO MZ SN GM UY VE PA AU IN GH TG BJ GW GN",
        [Landscape.Snow] = "NO SE FI IS CA RU",
        [Landscape.Forest] = "CR CD CG GA CM MY VN BN GY SR LA KH MM GQ CF LR SL CI NG UG PG BZ GT HN NI SV"
    }.SelectMany(x => x.Value.Split(' '), (x, code) => (Code: code, x.Key)).ToDictionary(x => x.Code, x => x.Key);

    public static LandscapeInfo InfoOf(Landscape landscape) => All.First(l => l.Landscape == landscape);

    /// <summary>A paisagem escolhida; senão, a do destino; senão, a do país.</summary>
    public static Landscape For(Landscape? chosen, string? destination, string? countryCode)
    {
        if (chosen is { } landscape)
            return landscape;

        foreach (var place in PlacesIn(destination))
        {
            if (Places.TryGetValue(place, out var known))
                return known;
            if (place.StartsWith("ilha", StringComparison.Ordinal))
                return Landscape.Island;
            if (place.StartsWith("serra ", StringComparison.Ordinal))
                return Landscape.Mountain;
            if (place.StartsWith("praia ", StringComparison.Ordinal))
                return Landscape.Beach;
        }

        // "Roma, Itália" sem o país escolhido: o país está escrito no destino
        countryCode ??= Countries.All.FirstOrDefault(c => PlacesIn(destination).Contains(Fold(c.Name)))?.Code;
        return countryCode is not null ? ByCountry.GetValueOrDefault(countryCode, Landscape.Countryside) : Landscape.Countryside;
    }

    /// <summary>
    /// O que se escreve no cartaz: o primeiro sítio do destino ("Lagos, Algarve" fica "Lagos"), o
    /// país ou, sem nenhum dos dois, o título.
    /// </summary>
    public static string PosterName(string? destination, string? countryCode, string title)
    {
        var first = destination?.Split([',', '(', '/', ';'], 2)[0].Trim();
        return !string.IsNullOrEmpty(first) ? first : Countries.NameOf(countryCode) ?? title;
    }

    private static IEnumerable<string> PlacesIn(string? destination) =>
        Fold(destination ?? "").Replace(" e ", ",").Split([',', '(', ')', '/', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Minúsculas e sem acentos. Feito à mão: no browser, o .NET nem sempre traz os dados para isso.</summary>
    private static string Fold(string text)
    {
        const string accented = "áàâãäéèêëíìîïóòôõöúùûüçñ";
        const string plain = "aaaaaeeeeiiiiooooouuuucn";
        return string.Concat(text.ToLowerInvariant().Select(c => accented.IndexOf(c) is var i and >= 0 ? plain[i] : c));
    }

    private static Dictionary<string, Landscape> Map(params (Landscape Landscape, string Names)[] groups) =>
        groups.SelectMany(g => g.Names.Split('|'), (g, name) => (Name: name, g.Landscape)).ToDictionary(x => x.Name, x => x.Landscape);
}
