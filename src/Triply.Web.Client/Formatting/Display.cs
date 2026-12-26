using System.Globalization;
using Triply.Application;

namespace Triply.Web.Client.Formatting;

/// <summary>
/// Textos a mostrar (datas, valores e nomes) em português europeu. Estão escritos à mão para não
/// dependerem dos dados de cultura do browser, porque o WebAssembly nem sempre os carrega todos.
/// </summary>
public static class Display
{
    public static readonly string[] Months =
    [
        "Janeiro", "Fevereiro", "Março", "Abril", "Maio", "Junho",
        "Julho", "Agosto", "Setembro", "Outubro", "Novembro", "Dezembro",
    ];

    public static readonly string[] MonthsShort =
        ["jan", "fev", "mar", "abr", "mai", "jun", "jul", "ago", "set", "out", "nov", "dez"];

    // Indexado por DayOfWeek (domingo = 0)
    private static readonly string[] WeekdaysShort = ["dom", "seg", "ter", "qua", "qui", "sex", "sáb"];

    public static string Short(DateOnly d) => $"{d.Day} {MonthsShort[d.Month - 1]}";

    public static string Long(DateOnly d) => $"{WeekdaysShort[(int)d.DayOfWeek]}, {d.Day} {MonthsShort[d.Month - 1]}";

    public static string Range(DateOnly start, DateOnly end)
    {
        if (start == end)
            return Long(start);
        if (start.Year == end.Year && start.Month == end.Month)
            return $"{start.Day}–{end.Day} {MonthsShort[end.Month - 1]}";
        return $"{Short(start)} – {Short(end)}";
    }

    /// <summary>Há quanto tempo, como numa rede social: "agora", "5 min", "3 h", "2 dias" e depois a data.</summary>
    public static string Ago(DateTime utc, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var elapsed = now - DateTime.SpecifyKind(utc, DateTimeKind.Utc);

        if (elapsed < TimeSpan.FromMinutes(1))
            return "agora";
        if (elapsed < TimeSpan.FromHours(1))
            return $"{(int)elapsed.TotalMinutes} min";
        if (elapsed < TimeSpan.FromDays(1))
            return $"{(int)elapsed.TotalHours} h";
        if (elapsed < TimeSpan.FromDays(7))
            return elapsed.TotalDays < 2 ? "1 dia" : $"{(int)elapsed.TotalDays} dias";

        var date = DateOnly.FromDateTime(utc);
        return date.Year == DateOnly.FromDateTime(now).Year ? Short(date) : $"{Short(date)} {date.Year}";
    }

    /// <summary>A inicial do nome, para o círculo de quem não tem fotografia.</summary>
    public static string Initial(string name) => name.Length == 0 ? "?" : name[..1].ToUpperInvariant();

    public static string Days(int n) => n == 1 ? "1 dia" : $"{n} dias";
    public static string Workdays(int n) => n == 1 ? "1 dia útil" : $"{n} dias úteis";

    public static string Label(EventType type) => type switch
    {
        EventType.Vacation => "Férias",
        EventType.Personal => "Pessoal",
        _ => "Outro",
    };

    public static string Label(HolidayKind kind) => kind switch
    {
        HolidayKind.National => "Feriado nacional",
        HolidayKind.Optional => "Feriado facultativo",
        _ => "Feriado municipal",
    };

    public static string Label(BookingType type) => type switch
    {
        BookingType.Flight => "Voo",
        BookingType.Transport => "Transporte",
        BookingType.Activity => "Atividade",
        _ => "Outro",
    };

    /// <summary>Duração de um percurso: "8 min", "1 h", "1 h 05".</summary>
    public static string Duration(double seconds)
    {
        var minutes = Math.Max(1, (int)Math.Round(seconds / 60));
        if (minutes < 60)
            return $"{minutes} min";
        var (h, m) = (minutes / 60, minutes % 60);
        return m == 0 ? $"{h} h" : $"{h} h {m:00}";
    }

    /// <summary>Como te deslocas: "a pé", "de carro", "de bicicleta".</summary>
    public static string Label(RouteMode mode) => mode switch
    {
        RouteMode.Car => "de carro",
        RouteMode.Bike => "de bicicleta",
        _ => "a pé",
    };

    public static string Label(PlaceKind kind) => kind switch
    {
        PlaceKind.Lodging => "Alojamento",
        PlaceKind.Airport => "Aeroporto",
        PlaceKind.Metro => "Estação de metro",
        PlaceKind.Bus => "Paragem de autocarro",
        PlaceKind.Train => "Estação de comboio",
        _ => "Local a visitar",
    };

    /// <summary>As categorias de despesa, pela ordem em que aparecem.</summary>
    public static IReadOnlyList<ExpenseCategory> Categories { get; } =
    [
        ExpenseCategory.Flights, ExpenseCategory.Transport, ExpenseCategory.Lodging, ExpenseCategory.Food,
        ExpenseCategory.Activities, ExpenseCategory.Shopping, ExpenseCategory.Other,
    ];

    public static string Label(ExpenseCategory category) => category switch
    {
        ExpenseCategory.Flights => "Voos",
        ExpenseCategory.Transport => "Transportes",
        ExpenseCategory.Lodging => "Alojamento",
        ExpenseCategory.Food => "Alimentação",
        ExpenseCategory.Activities => "Atividades",
        ExpenseCategory.Shopping => "Compras",
        _ => "Outros",
    };

    private static readonly NumberFormatInfo Portuguese = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = " ", // espaço fino inquebrável, como na norma portuguesa
        NumberGroupSizes = [3],
    };

    /// <summary>Uma taxa de câmbio, sem zeros à direita: 0,935454.</summary>
    public static string Rate(decimal rate) => rate.ToString("#,0.########", Portuguese);

    /// <summary>Valor na moeda da viagem (1234.5 → "1 234,50 €").</summary>
    public static string Money(decimal value, string currency = Currencies.Default) =>
        (value < 0 ? "-" : "") + Math.Abs(value).ToString("#,0.00", Portuguese) + " " + Currencies.SymbolOf(currency);

    /// <summary>A hora de uma atividade ("10:00" ou "10:00–12:30"), ou null se não tiver.</summary>
    public static string? Times(PlanPlaceDto place) => (place.StartTime, place.EndTime) switch
    {
        (null, _) => null,
        ({ } from, null) => $"{from:HH:mm}",
        ({ } from, { } to) => $"{from:HH:mm}–{to:HH:mm}",
    };

    /// <summary>Destino e país ("Roma, Itália"), ou só o que houver. Null se não houver nenhum.</summary>
    public static string? Place(string? destination, string? countryCode)
    {
        var country = Countries.NameOf(countryCode);
        if (string.IsNullOrWhiteSpace(destination))
            return country;
        return country is null || destination.Contains(country, StringComparison.CurrentCultureIgnoreCase) ? destination : $"{destination}, {country}";
    }

    /// <summary>Distância: "850 m" abaixo de 1 km, depois "1,2 km" (ou "35 km" a partir de 10 km).</summary>
    public static string Km(double km) => km switch
    {
        < 1 => $"{Math.Round(km * 1000 / 10) * 10:0} m",
        < 10 => km.ToString("0.0", Portuguese) + " km",
        _ => $"{Math.Round(km):0} km",
    };

    /// <summary>Sufixo CSS de cada tipo (ev-vacation, ev-personal, ev-other).</summary>
    public static string Css(EventType type) => "ev-" + type.ToString().ToLowerInvariant();
}
