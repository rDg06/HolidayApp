namespace Triply.Application.Validation;

/// <summary>Anos suportados pela aplicação (calendário, feriados e entradas).</summary>
public static class YearRange
{
    public const int Min = 1900;
    public const int Max = 2200;

    public static bool IsValid(int year) => year is >= Min and <= Max;

    public static string Message => $"O ano tem de estar entre {Min} e {Max}.";
}

/// <summary>
/// Validação partilhada: o cliente usa-a para dar feedback imediato e o servidor aplica-a
/// outra vez (nunca se confia só no cliente).
/// </summary>
public static class CalendarEventValidator
{
    public const int TitleMaxLength = 120;
    public const int NotesMaxLength = 1000;
    public const int MaxDurationDays = 366;

    public static Dictionary<string, string[]> Validate(SaveCalendarEventRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.Title))
            errors[nameof(request.Title)] = ["O título é obrigatório."];
        else if (request.Title.Trim().Length > TitleMaxLength)
            errors[nameof(request.Title)] = [$"O título não pode ter mais de {TitleMaxLength} caracteres."];

        // Fora destes anos, as contas dos dias (feriados, Páscoa, dias úteis) deixam de fazer sentido
        if (!YearRange.IsValid(request.StartDate.Year) || !YearRange.IsValid(request.EndDate.Year))
            errors[nameof(request.StartDate)] = [YearRange.Message];
        else if (request.EndDate < request.StartDate)
            errors[nameof(request.EndDate)] = ["A data de fim não pode ser anterior à data de início."];
        else if (request.EndDate.DayNumber - request.StartDate.DayNumber + 1 > MaxDurationDays)
            errors[nameof(request.EndDate)] = [$"Uma entrada não pode ter mais de {MaxDurationDays} dias."];

        if (!Enum.IsDefined(request.Type))
            errors[nameof(request.Type)] = ["Tipo de entrada inválido."];

        if (request.Notes is { Length: > NotesMaxLength })
            errors[nameof(request.Notes)] = [$"As notas não podem ter mais de {NotesMaxLength} caracteres."];

        return errors;
    }
}

public static class TripValidator
{
    public const int DestinationMaxLength = 120;
    public const int DescriptionMaxLength = 2000;

    public static Dictionary<string, string[]> Validate(SaveTripRequest request)
    {
        // O título, as datas e as notas têm as regras das outras entradas do calendário
        var errors = CalendarEventValidator.Validate(
            new SaveCalendarEventRequest(request.Title, request.StartDate, request.EndDate, EventType.Vacation, request.Notes));

        if (request.Destination is { Length: > DestinationMaxLength })
            errors[nameof(request.Destination)] = [$"O destino não pode ter mais de {DestinationMaxLength} caracteres."];

        if (!string.IsNullOrWhiteSpace(request.CountryCode) && !Countries.IsValid(request.CountryCode))
            errors[nameof(request.CountryCode)] = ["Escolhe um país da lista."];

        if (!string.IsNullOrWhiteSpace(request.Currency) && !Currencies.IsValid(request.Currency))
            errors[nameof(request.Currency)] = ["Escolhe uma moeda da lista."];

        if (request.Description is { Length: > DescriptionMaxLength })
            errors[nameof(request.Description)] = [$"A descrição não pode ter mais de {DescriptionMaxLength} caracteres."];

        return errors;
    }
}

public static class VacationPlanValidator
{
    public const int ShortTextMaxLength = 120;
    public const int ReferenceMaxLength = 60;
    public const int UrlMaxLength = 500;
    public const int NotesMaxLength = 500;
    public const int DayNotesMaxLength = 2000;
    public const int LodgingNotesMaxLength = 2000;
    public const int AddressMaxLength = 300;
    public const int TaskMaxLength = 200;
    public const int MaxBookings = 50;
    public const int MaxTasks = 200;
    public const int MaxPlaces = 200;
    public const decimal MaxAmount = 1_000_000m;

    /// <summary>Valida o plano e garante que as reservas e os locais ficam dentro das datas da viagem.</summary>
    public static Dictionary<string, string[]> Validate(VacationPlanDto plan, DateOnly tripStart, DateOnly tripEnd)
    {
        var errors = Validate(plan);
        if (errors.ContainsKey(MalformedKey))
            return errors;

        bool Outside(DateOnly? date) => date is { } d && (d < tripStart || d > tripEnd);
        static string Label(string? name) => string.IsNullOrWhiteSpace(name) ? "sem nome" : $"\"{name.Trim()}\"";

        var outsideBookings = plan.Bookings.Where(b => Outside(b.Date)).Select(b => Label(b.Name)).ToList();
        if (outsideBookings.Count > 0)
        {
            var message = $"Os dias das reservas têm de estar entre {Format(tripStart)} e {Format(tripEnd)} ({string.Join(", ", outsideBookings)}).";
            errors[nameof(plan.Bookings)] = [.. errors.GetValueOrDefault(nameof(plan.Bookings)) ?? [], message];
        }

        var outsidePlaces = plan.Places.Where(p => Outside(p.Date) || Outside(p.EndDate)).Select(p => Label(p.Name)).ToList();
        if (outsidePlaces.Count > 0)
        {
            var message = $"Os dias dos locais têm de estar entre {Format(tripStart)} e {Format(tripEnd)} ({string.Join(", ", outsidePlaces)}).";
            errors[nameof(plan.Places)] = [.. errors.GetValueOrDefault(nameof(plan.Places)) ?? [], message];
        }

        var backwards = plan.Places
            .Where(p => p.Date is { } from && p.EndDate is { } to && to < from)
            .Select(p => Label(p.Name))
            .ToList();
        if (backwards.Count > 0)
        {
            var message = $"O check-out não pode ser antes do check-in ({string.Join(", ", backwards)}).";
            errors[nameof(plan.Places)] = [.. errors.GetValueOrDefault(nameof(plan.Places)) ?? [], message];
        }

        return errors;
    }

    private static string Format(DateOnly date) => date.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Chave de erro para pedidos mal formados (listas em falta ou com itens vazios).</summary>
    public const string MalformedKey = "Plan";

    public static Dictionary<string, string[]> Validate(VacationPlanDto plan)
    {
        // Os pedidos à API podem trazer listas ou itens nulos: é um erro do pedido, não do servidor
        if (plan.Bookings is null || plan.Days is null || plan.Tasks is null || plan.Places is null
            || plan.Bookings.Contains(null!) || plan.Days.Contains(null!) || plan.Tasks.Contains(null!)
            || plan.Places.Contains(null!))
        {
            return new Dictionary<string, string[]> { [MalformedKey] = ["O plano enviado tem listas ou itens vazios."] };
        }

        var errors = new Dictionary<string, List<string>>();

        void Add(string key, string message)
        {
            if (!errors.TryGetValue(key, out var list))
                errors[key] = list = [];
            if (!list.Contains(message))
                list.Add(message);
        }

        if (!Enum.IsDefined(plan.RouteMode))
            Add(nameof(plan.RouteMode), "Modo de percurso inválido.");

        if (plan.Bookings.Count > MaxBookings)
            Add(nameof(plan.Bookings), $"Não podes ter mais de {MaxBookings} reservas.");

        foreach (var booking in plan.Bookings)
        {
            if (!Enum.IsDefined(booking.Type))
                Add(nameof(plan.Bookings), "Tipo de reserva inválido.");
            if (string.IsNullOrWhiteSpace(booking.Name))
                Add(nameof(plan.Bookings), "Todas as reservas precisam de um nome.");
            else if (booking.Name.Trim().Length > ShortTextMaxLength)
                Add(nameof(plan.Bookings), $"O nome da reserva não pode ter mais de {ShortTextMaxLength} caracteres.");
            if (booking.Reference is { Length: > ReferenceMaxLength })
                Add(nameof(plan.Bookings), $"A referência da reserva não pode ter mais de {ReferenceMaxLength} caracteres.");
            if (booking.Notes is { Length: > NotesMaxLength })
                Add(nameof(plan.Bookings), $"As notas da reserva não podem ter mais de {NotesMaxLength} caracteres.");
            if (!string.IsNullOrWhiteSpace(booking.Url) && !IsSafeUrl(booking.Url))
                Add(nameof(plan.Bookings), "O link tem de começar por http:// ou https://.");
            if (booking.Cost is < 0 or > MaxAmount)
                Add(nameof(plan.Bookings), $"O custo da reserva tem de estar entre 0 e {MaxAmount:0}.");
        }

        if (plan.Days.Count > CalendarEventValidator.MaxDurationDays)
            Add(nameof(plan.Days), "O plano tem demasiados dias.");

        foreach (var day in plan.Days)
        {
            if (day.Place is { Length: > ShortTextMaxLength })
                Add(nameof(plan.Days), $"O local de cada dia não pode ter mais de {ShortTextMaxLength} caracteres.");
            if (day.Notes is { Length: > DayNotesMaxLength })
                Add(nameof(plan.Days), $"As notas de cada dia não podem ter mais de {DayNotesMaxLength} caracteres.");
        }

        if (plan.Tasks.Count > MaxTasks)
            Add(nameof(plan.Tasks), $"Não podes ter mais de {MaxTasks} tarefas.");

        foreach (var task in plan.Tasks)
        {
            if (string.IsNullOrWhiteSpace(task.Text))
                Add(nameof(plan.Tasks), "As tarefas não podem estar vazias.");
            else if (task.Text.Trim().Length > TaskMaxLength)
                Add(nameof(plan.Tasks), $"Cada tarefa não pode ter mais de {TaskMaxLength} caracteres.");
            if (task.DueDate is { Year: < 2000 or > 2100 })
                Add(nameof(plan.Tasks), "O prazo de uma tarefa não é uma data válida.");
        }

        if (plan.Places.Count > MaxPlaces)
            Add(nameof(plan.Places), $"Não podes ter mais de {MaxPlaces} atividades e locais.");

        foreach (var place in plan.Places)
        {
            if (!Enum.IsDefined(place.Kind))
                Add(nameof(plan.Places), "Tipo de local inválido.");
            if (string.IsNullOrWhiteSpace(place.Name))
                Add(nameof(plan.Places), "Todos os locais precisam de um nome.");
            else if (place.Name.Trim().Length > ShortTextMaxLength)
                Add(nameof(plan.Places), $"O nome do local não pode ter mais de {ShortTextMaxLength} caracteres.");
            if (place.Notes is { } notes && notes.Length > NotesMaxLengthOf(place))
                Add(nameof(plan.Places), $"As notas {(place.IsLodging ? "do alojamento" : "do local")} não podem ter mais de {NotesMaxLengthOf(place)} caracteres.");
            if (place.Address is { Length: > AddressMaxLength })
                Add(nameof(plan.Places), $"A morada do alojamento não pode ter mais de {AddressMaxLength} caracteres.");
            if (place.Reference is { Length: > ReferenceMaxLength })
                Add(nameof(plan.Places), $"A referência do alojamento não pode ter mais de {ReferenceMaxLength} caracteres.");
            if (place.Cost is < 0 or > MaxAmount)
                Add(nameof(plan.Places), $"O preço do alojamento tem de estar entre 0 e {MaxAmount:0}.");
            if (!string.IsNullOrWhiteSpace(place.Url) && !IsSafeUrl(place.Url))
                Add(nameof(plan.Places), "O link do local tem de começar por http:// ou https://.");
            if (!ValidLocation(place))
                Add(nameof(plan.Places), "Coordenadas do local inválidas.");
            if (place.EndTime is not null && place.StartTime is null)
                Add(nameof(plan.Places), "Para teres uma hora de fim, indica também a de início.");
        }

        return errors.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
    }

    /// <summary>As notas do alojamento podem ser maiores: juntam as da reserva e as do mapa.</summary>
    public static int NotesMaxLengthOf(PlanPlaceDto place) => place.IsLodging ? LodgingNotesMaxLength : NotesMaxLength;

    /// <summary>As duas coordenadas certas, ou nenhuma (não está no mapa).</summary>
    private static bool ValidLocation(PlanPlaceDto place) =>
        place.HasLocation
            ? double.IsFinite(place.Latitude.Value) && place.Latitude is >= -90 and <= 90
              && double.IsFinite(place.Longitude.Value) && place.Longitude is >= -180 and <= 180
            : place.Latitude is null && place.Longitude is null;

    /// <summary>Só aceita links http(s), para impedir "javascript:" e semelhantes.</summary>
    public static bool IsSafeUrl(string? url) =>
        url is { Length: > 0 and <= UrlMaxLength }
        && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

public static class ExpenseValidator
{
    public const int MaxExpenses = 500;
    public const int MaxPayments = 500;
    public const int NotesMaxLength = 2000;
    public const int RateDecimals = 8;

    /// <summary>Alto de propósito: há moedas em que um jantar custa centenas de milhares.</summary>
    public const decimal MaxAmount = 1_000_000_000m;
    public const decimal MaxRate = 1_000_000m;

    public static Dictionary<string, string[]> Validate(SaveExpenseRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Enum.IsDefined(request.Category))
            errors[nameof(request.Category)] = ["Categoria de despesa inválida."];
        if (request.Amount is < 0.01m or > MaxAmount)
            errors[nameof(request.Amount)] = [$"O valor da despesa tem de estar entre 0,01 e {MaxAmount:0}."];
        if (request.Description is { Length: > VacationPlanValidator.ShortTextMaxLength })
            errors[nameof(request.Description)] = [$"A descrição não pode ter mais de {VacationPlanValidator.ShortTextMaxLength} caracteres."];
        if (!Currencies.IsValid(request.Currency))
            errors[nameof(request.Currency)] = ["Escolhe uma moeda da lista."];
        if (request.Rate is < 0.00000001m or > MaxRate)
            errors[nameof(request.Rate)] = ["A taxa de câmbio tem de ser maior do que zero."];
        return errors;
    }

    public static Dictionary<string, string[]> Validate(SavePaymentRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Amount is < 0.01m or > MaxAmount)
            errors[nameof(request.Amount)] = [$"O valor do pagamento tem de estar entre 0,01 e {MaxAmount:0}."];
        if (string.IsNullOrWhiteSpace(request.From) || string.IsNullOrWhiteSpace(request.To) || request.From == request.To)
            errors[nameof(request.To)] = ["Escolhe duas pessoas diferentes."];
        if (request.Date.Year is < 2000 or > 2100)
            errors[nameof(request.Date)] = ["Escolhe o dia do pagamento."];
        return errors;
    }

    public static Dictionary<string, string[]> Validate(ExpenseCategory category, SaveBudgetRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Enum.IsDefined(category))
            errors[nameof(category)] = ["Categoria de despesa inválida."];
        if (request.Amount is < 0 or > MaxAmount)
            errors[nameof(request.Amount)] = [$"O orçamento tem de estar entre 0 e {MaxAmount:0}."];
        if (request.Notes is { Length: > NotesMaxLength })
            errors[nameof(request.Notes)] = [$"As notas não podem ter mais de {NotesMaxLength} caracteres."];
        return errors;
    }
}

public static class AccountValidator
{
    public const int EmailMaxLength = 254;
    public const int NameMaxLength = 60;
    public const int PasswordMinLength = 8;
    public const int PasswordMaxLength = 128;
    public const int UsernameMinLength = 3;
    public const int UsernameMaxLength = 30;
    public const int BioMaxLength = 300;

    /// <summary>Username normalizado (sem espaços, sem "@" no início, em minúsculas): é assim que se guarda e procura.</summary>
    public static string NormaliseUsername(string? username) => (username ?? "").Trim().TrimStart('@').ToLowerInvariant();

    /// <summary>De 3 a 30 caracteres: letras a–z, números, "." e "_", a começar por uma letra ou número.</summary>
    public static List<string> ValidateUsername(string? username)
    {
        var clean = NormaliseUsername(username);
        if (clean.Length == 0)
            return ["Escolhe um nome de utilizador."];
        if (clean.Length < UsernameMinLength || clean.Length > UsernameMaxLength)
            return [$"O nome de utilizador tem de ter entre {UsernameMinLength} e {UsernameMaxLength} caracteres."];
        if (!clean.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_') || !char.IsAsciiLetterOrDigit(clean[0]))
            return ["O nome de utilizador só pode ter letras (a–z, sem acentos), números, \".\" e \"_\", e começa por uma letra ou número."];
        return [];
    }

    /// <summary>
    /// Um username feito a partir do email (ex.: "Ana.Silva+x@mail.com" → "ana.silva"), para as
    /// contas que não escolheram um. Pode precisar de um número no fim, se estiver ocupado.
    /// </summary>
    public static string UsernameFromEmail(string? email)
    {
        var local = NormaliseEmail(email).Split('@')[0].Split('+')[0];
        var clean = new string(local.Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_').ToArray()).Trim('.', '_');
        if (clean.Length > UsernameMaxLength - 4)
            clean = clean[..(UsernameMaxLength - 4)].Trim('.', '_');
        return clean.Length < UsernameMinLength ? $"user{clean}" : clean;
    }

    /// <summary>Email normalizado (sem espaços, em minúsculas): é assim que se guarda e procura.</summary>
    public static string NormaliseEmail(string? email) => (email ?? "").Trim().ToLowerInvariant();

    /// <summary>Erros de uma conta nova (mensagens prontas a mostrar).</summary>
    public static List<string> ValidateNew(string? name, string? email, string? password)
    {
        var errors = ValidateName(name);
        if (!IsValidEmail(email))
            errors.Add("Escreve um email válido.");

        errors.AddRange(ValidatePassword(password));
        return errors;
    }

    /// <summary>
    /// Verificação simples: algo@algo.algo, sem espaços. A verificação real é a confirmação por
    /// email (entrega da autenticação).
    /// </summary>
    public static bool IsValidEmail(string? email)
    {
        var clean = NormaliseEmail(email);
        var at = clean.IndexOf('@');
        return clean.Length <= EmailMaxLength && at >= 1 && clean.LastIndexOf('.') >= at + 2
            && !clean.EndsWith('.') && !clean.Contains(' ') && clean.Count(c => c == '@') == 1;
    }

    public static List<string> ValidateName(string? name)
    {
        var cleanName = (name ?? "").Trim();
        if (cleanName.Length == 0)
            return ["Escreve o teu nome."];
        return cleanName.Length > NameMaxLength ? [$"O nome não pode ter mais de {NameMaxLength} caracteres."] : [];
    }

    public static List<string> ValidateProfile(string? bio, string? countryCode)
    {
        var errors = new List<string>();
        if ((bio ?? "").Trim().Length > BioMaxLength)
            errors.Add($"A biografia não pode ter mais de {BioMaxLength} caracteres.");
        if (!string.IsNullOrWhiteSpace(countryCode) && !Countries.IsValid(countryCode))
            errors.Add("Escolhe um país da lista.");
        return errors;
    }

    public static List<string> ValidatePassword(string? password)
    {
        if ((password ?? "").Length < PasswordMinLength)
            return [$"A password tem de ter pelo menos {PasswordMinLength} caracteres."];
        return password!.Length > PasswordMaxLength ? [$"A password não pode ter mais de {PasswordMaxLength} caracteres."] : [];
    }
}

public static class VisitedPlaceValidator
{
    public const int NameMaxLength = 120;
    public const int CountryMaxLength = 100;
    public const int MinYear = 1900;

    /// <summary>Nome, coordenadas e ano (de 1900 até este ano: são sítios onde já estiveste).</summary>
    public static Dictionary<string, string[]> Validate(SaveVisitedPlaceRequest request, int currentYear)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.Name))
            errors[nameof(request.Name)] = ["Escolhe o local."];
        else if (request.Name.Trim().Length > NameMaxLength)
            errors[nameof(request.Name)] = [$"O nome do local não pode ter mais de {NameMaxLength} caracteres."];

        if (request.Country is { Length: > CountryMaxLength })
            errors[nameof(request.Country)] = [$"O país não pode ter mais de {CountryMaxLength} caracteres."];

        if (!double.IsFinite(request.Latitude) || request.Latitude is < -90 or > 90
            || !double.IsFinite(request.Longitude) || request.Longitude is < -180 or > 180)
            errors["Coordinates"] = ["Coordenadas do local inválidas."];

        if (request.Year < MinYear || request.Year > currentYear)
            errors[nameof(request.Year)] = [$"O ano tem de estar entre {MinYear} e {currentYear}."];

        return errors;
    }
}

public static class CommentValidator
{
    public const int TextMaxLength = 500;

    /// <summary>O erro a mostrar, ou null se o comentário estiver bem.</summary>
    public static string? Validate(string? text)
    {
        var clean = (text ?? "").Trim();
        if (clean.Length == 0)
            return "Escreve alguma coisa primeiro.";
        return clean.Length > TextMaxLength ? $"Um comentário não pode ter mais de {TextMaxLength} caracteres." : null;
    }
}

public static class SettingsValidator
{
    public const int MaxAnnualVacationDays = 60;
    public const int MunicipalNameMaxLength = 80;

    public static Dictionary<string, string[]> Validate(UserSettingsDto settings)
    {
        var errors = new Dictionary<string, string[]>();

        if (settings.AnnualVacationDays is < 0 or > MaxAnnualVacationDays)
            errors[nameof(settings.AnnualVacationDays)] = [$"Os dias de férias têm de estar entre 0 e {MaxAnnualVacationDays}."];

        var hasMonth = settings.MunicipalHolidayMonth is not null;
        var hasDay = settings.MunicipalHolidayDay is not null;

        if (hasMonth != hasDay)
        {
            errors[nameof(settings.MunicipalHolidayDay)] = ["Indica o mês e o dia do feriado municipal (ou deixa os dois vazios)."];
        }
        else if (settings.MunicipalHolidayMonth is int month && settings.MunicipalHolidayDay is int day)
        {
            if (month is < 1 or > 12)
                errors[nameof(settings.MunicipalHolidayMonth)] = ["Mês inválido."];
            else if (day < 1 || day > DateTime.DaysInMonth(2024, month)) // 2024 é bissexto: aceita 29/02
                errors[nameof(settings.MunicipalHolidayDay)] = ["Dia inválido para o mês escolhido."];
        }

        if (settings.MunicipalHolidayName is { Length: > MunicipalNameMaxLength })
            errors[nameof(settings.MunicipalHolidayName)] = [$"O nome não pode ter mais de {MunicipalNameMaxLength} caracteres."];

        return errors;
    }
}

/// <summary>O que se aceita como fotografia de perfil. O conteúdo é verificado pela API.</summary>
public static class AvatarRules
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public const string AcceptedTypes = "image/jpeg,image/png,image/webp";
    public const string TooLarge = "A fotografia é demasiado grande: o máximo são 5 MB.";
}

/// <summary>Regras das publicações.</summary>
public static class PostRules
{
    public const int MaxPhotos = 10;
    public const int MaxPhotoBytes = 10 * 1024 * 1024;
    public const int CaptionMaxLength = 2000;
    public const string PhotoTooLarge = "A fotografia é demasiado grande: o máximo são 10 MB.";

    /// <summary>O erro a mostrar, ou null se estiver tudo bem.</summary>
    public static string? Validate(CreatePostRequest request)
    {
        if (request.PhotoIds is not { Count: > 0 })
            return "Escolhe pelo menos uma fotografia.";
        if (request.PhotoIds.Count > MaxPhotos)
            return $"Uma publicação não pode ter mais de {MaxPhotos} fotografias.";
        if (request.PhotoIds.Distinct().Count() != request.PhotoIds.Count)
            return "Há fotografias repetidas.";
        return request.Caption?.Trim().Length > CaptionMaxLength ? $"A legenda não pode ter mais de {CaptionMaxLength} caracteres." : null;
    }
}
