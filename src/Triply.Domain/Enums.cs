using System.Text.Json.Serialization;

namespace Triply.Domain;

/// <summary>Kind of calendar entry.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EventType>))]
public enum EventType
{
    /// <summary>Vacation days (count against the yearly allowance).</summary>
    Vacation = 0,

    /// <summary>Personal appointments (do not use vacation days).</summary>
    Personal = 1,

    /// <summary>Anything else.</summary>
    Other = 2,
}

/// <summary>Kind of public holiday.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HolidayKind>))]
public enum HolidayKind
{
    National = 0,
    Optional = 1,
    Municipal = 2,
}

/// <summary>Tipo de reserva. O alojamento não está aqui: é um local do plano (<see cref="PlaceKind.Lodging"/>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BookingType>))]
public enum BookingType
{
    Flight = 0,
    Transport = 2,
    Activity = 3,
    Other = 4,
}

/// <summary>How people get around between the places of a day (for the route and times on the map).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RouteMode>))]
public enum RouteMode
{
    Walk = 0,
    Car = 1,
    Bike = 2,
}

/// <summary>Kind of place on the vacation map.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PlaceKind>))]
public enum PlaceKind
{
    /// <summary>A place to visit: has a number, a day and "visited".</summary>
    Visit = 0,

    /// <summary>Where you sleep: has a first and a last day.</summary>
    Lodging = 1,

    Airport = 2,
    Metro = 3,
    Bus = 4,
    Train = 5,
}

/// <summary>
/// Categoria de uma despesa. Os números dão a ordem das cores no gráfico, por isso os voos, que vieram
/// depois, estão no fim (a ordem na interface é a de <c>Display.Categories</c>).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExpenseCategory>))]
public enum ExpenseCategory
{
    Transport = 0,
    Lodging = 1,
    Food = 2,
    Activities = 3,
    Shopping = 4,
    Other = 5,
    Flights = 6,
}

/// <summary>What the signed-in person can do with a trip.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TripRole>))]
public enum TripRole
{
    /// <summary>Cannot see it (private and not added to it).</summary>
    None = 0,

    /// <summary>Not added to it, but the trip is public: view only.</summary>
    PublicViewer = 1,

    /// <summary>Added to the trip, view only.</summary>
    Viewer = 2,

    /// <summary>Added to the trip and can change the plan.</summary>
    Editor = 3,

    /// <summary>Created the trip: everything (dates, people, public or private, delete).</summary>
    Owner = 4,
}

/// <summary>A paisagem desenhada no cartaz de uma viagem sem fotografia de capa.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Landscape>))]
public enum Landscape
{
    Island,
    Mountain,
    City,
    Desert,
    Beach,
    Snow,
    Forest,
    Countryside
}
