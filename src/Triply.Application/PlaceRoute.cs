namespace Triply.Application;

/// <summary>Uma paragem do percurso de um dia, com a distância desde a anterior.</summary>
public sealed record RouteStop(PlanPlaceDto Place, double? KmFromPrevious);

/// <summary>
/// O que se faz em cada dia: sai do alojamento onde se acordou, passa pelas atividades desse dia
/// (pela ordem da lista) e acaba no alojamento onde se dorme (se for outro, no dia da mudança).
/// Os transportes sem dia ficam de fora. As distâncias são em linha reta.
/// </summary>
public static class PlaceRoute
{
    /// <summary>Tudo o que há neste dia, por ordem, esteja ou não no mapa.</summary>
    public static List<PlanPlaceDto> ItemsOn(IReadOnlyList<PlanPlaceDto> places, DateOnly day)
    {
        var lodgings = places.Where(p => p.StaysOn(day)).OrderBy(p => p.Date).ToList();

        var items = new List<PlanPlaceDto>();
        if (lodgings.Count > 0)
            items.Add(lodgings[0]);
        items.AddRange(places.Where(p => !p.IsLodging && p.Date == day));
        if (lodgings.Count > 1)
            items.Add(lodgings[^1]);
        return items;
    }

    /// <summary>O percurso deste dia: só o que está marcado no mapa.</summary>
    public static List<RouteStop> ForDay(IReadOnlyList<PlanPlaceDto> places, DateOnly day)
    {
        var path = ItemsOn(places, day).Where(p => p.HasLocation).ToList();
        return path.Select((p, i) => new RouteStop(p, i == 0 ? null : DistanceKm(path[i - 1], p))).ToList();
    }

    /// <summary>Distância total do percurso (km, em linha reta).</summary>
    public static double TotalKm(IEnumerable<RouteStop> stops) => stops.Sum(s => s.KmFromPrevious ?? 0);

    /// <summary>Distância em linha reta entre dois locais marcados no mapa (fórmula de Haversine), em km.</summary>
    public static double DistanceKm(PlanPlaceDto a, PlanPlaceDto b)
    {
        if (!a.HasLocation || !b.HasLocation)
            throw new ArgumentException("Os dois locais têm de estar no mapa.");

        const double EarthRadiusKm = 6371.0;
        static double Rad(double degrees) => degrees * Math.PI / 180;

        var dLat = Rad(b.Latitude.Value - a.Latitude.Value);
        var dLng = Rad(b.Longitude.Value - a.Longitude.Value);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(Rad(a.Latitude.Value)) * Math.Cos(Rad(b.Latitude.Value)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}
