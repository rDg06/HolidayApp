using System.Text.Json.Serialization;

namespace Triply.Application;

/// <summary>Uma entrada do calendário. As viagens aparecem como férias (<see cref="EventType.Vacation"/>).</summary>
public sealed record CalendarEventDto(
    Guid Id,
    string Title,
    DateOnly StartDate,
    DateOnly EndDate,
    EventType Type,
    string? Notes);

/// <summary>Criar ou mudar uma entrada do calendário. Do tipo "férias", cria ou muda uma viagem.</summary>
public sealed record SaveCalendarEventRequest(
    string Title,
    DateOnly StartDate,
    DateOnly EndDate,
    EventType Type,
    string? Notes);

/// <summary>Public holiday on a given day.</summary>
public sealed record HolidayDto(DateOnly Date, string Name, HolidayKind Kind);

/// <summary>"Bridge" suggestion: one vacation day that, next to a holiday, makes a long weekend.</summary>
public sealed record BridgeSuggestionDto(
    DateOnly HolidayDate,
    string HolidayName,
    DateOnly SuggestedDayOff,
    int ConsecutiveDaysOff,
    bool AlreadyBooked);

/// <summary>Yearly vacation allowance summary.</summary>
public sealed record YearSummaryDto(
    int Year,
    int AnnualVacationDays,
    int UsedVacationDays,
    int RemainingVacationDays,
    IReadOnlyList<BridgeSuggestionDto> Bridges);

/// <summary>Os dados de uma viagem, como quem pede a vê.</summary>
/// <param name="Notes">Só para quem participa: vem a null para quem a vê por ser pública.</param>
/// <param name="Version">Muda sempre que os dados são guardados (0 = nunca mudaram).</param>
/// <param name="Landscape">A paisagem que alguém escolheu para o cartaz, ou null se for automática.</param>
public sealed record TripDto(
    Guid Id,
    string Title,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Destination,
    string? CountryCode,
    string Currency,
    string? Description,
    string? Notes,
    TripRole Role,
    long Version,
    CoverDto? Cover = null,
    Landscape? Landscape = null);

/// <summary>Escolher a paisagem do cartaz. Null: volta a ser automática.</summary>
public sealed record SetLandscapeRequest(Landscape? Landscape);

/// <summary>A fotografia de capa de uma viagem: a versão grande e a pequena.</summary>
public sealed record CoverDto(string Url, string ThumbnailUrl);

/// <summary>Criar uma viagem ou mudar os dados dela.</summary>
/// <param name="Version">
/// A versão que foi aberta: se já não for a atual, alguém guardou entretanto e o pedido é recusado.
/// Sem versão, guarda sempre.
/// </param>
public sealed record SaveTripRequest(
    string Title,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Destination = null,
    string? CountryCode = null,
    string Currency = Currencies.Default,
    string? Description = null,
    string? Notes = null,
    long? Version = null);

/// <summary>
/// O plano de uma viagem: reservas, dias, tarefas, despesas e locais. São classes mutáveis para a
/// página poder editar os campos diretamente.
/// </summary>
public sealed class VacationPlanDto
{
    public List<PlanBookingDto> Bookings { get; set; } = [];
    public List<PlanDayDto> Days { get; set; } = [];
    public List<PlanTaskDto> Tasks { get; set; } = [];
    public List<PlanPlaceDto> Places { get; set; } = [];

    /// <summary>How people get around between places (route and times on the map): walking by default.</summary>
    public RouteMode RouteMode { get; set; }

    /// <summary>
    /// Version of what is saved (changes on every save; 0 = no plan yet).
    /// When saving, if this is not the current version someone else saved in the meantime and
    /// the save is rejected instead of wiping their changes. Without a version (null) it always saves.
    /// </summary>
    public long? Version { get; set; }

    /// <summary>Os alojamentos, que estão na lista de locais.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<PlanPlaceDto> Lodgings => Places.Where(p => p.IsLodging);

    /// <summary>O que custam as reservas e os alojamentos.</summary>
    public decimal BookingsTotal() => Bookings.Sum(b => b.Cost ?? 0) + Lodgings.Sum(l => l.Cost ?? 0);
}

/// <summary>
/// Uma atividade do itinerário (local a visitar, transporte ou outra) ou um alojamento. O sítio no
/// mapa é opcional.
/// </summary>
public sealed class PlanPlaceDto
{
    /// <summary>O id da atividade ou do alojamento, dado pelo servidor ao guardar.</summary>
    public Guid? Id { get; set; }

    public string Name { get; set; } = "";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    /// <summary>Está marcado no mapa.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Latitude), nameof(Longitude))]
    public bool HasLocation => Latitude is not null && Longitude is not null;

    /// <summary>
    /// O dia (aparece no "Dia a dia"). No alojamento é o primeiro dia da estadia. Um transporte sem
    /// dia aparece em todos os dias.
    /// </summary>
    public DateOnly? Date { get; set; }

    /// <summary>Só no alojamento: último dia da estadia (inclusive). Sem valor, é um só dia.</summary>
    public DateOnly? EndDate { get; set; }

    /// <summary>A que horas começa (o alojamento não tem horas).</summary>
    public TimeOnly? StartTime { get; set; }

    /// <summary>A que horas acaba. Só com hora de início; se for menor, acaba depois da meia-noite.</summary>
    public TimeOnly? EndTime { get; set; }

    /// <summary>Horário, preço dos bilhetes, dicas…</summary>
    public string? Notes { get; set; }

    /// <summary>Link (site oficial, bilhetes, reserva do alojamento…).</summary>
    public string? Url { get; set; }

    /// <summary>Só no alojamento.</summary>
    public string? Address { get; set; }

    /// <summary>Só no alojamento: o código da reserva.</summary>
    public string? Reference { get; set; }

    /// <summary>Só no alojamento: preço total, na moeda da viagem. Conta no orçamento.</summary>
    public decimal? Cost { get; set; }

    /// <summary>Só no alojamento: o nome de utilizador de quem o pagou. Só conta com preço.</summary>
    public string? PaidBy { get; set; }

    /// <summary>Só no alojamento: por quem se divide (nomes de utilizador). Vazia: é só de quem pagou.</summary>
    public List<string> SplitBetween { get; set; } = [];

    /// <summary>É um alojamento com dados da reserva, que se perdem se for apagado ou mudar de tipo.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasBooking => IsLodging && (Cost is not null || !string.IsNullOrWhiteSpace(Reference));

    public bool Visited { get; set; }

    /// <summary>Visit, lodging or transport point (airport, metro, bus, train).</summary>
    public PlaceKind Kind { get; set; }

    /// <summary>
    /// Where we stay (hotel, house…): house icon, no number and no "visited".
    /// Shortcut for <see cref="Kind"/>; still in the JSON so older plans can be read.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsLodging
    {
        get => Kind == PlaceKind.Lodging;
        set
        {
            if (value)
                Kind = PlaceKind.Lodging;
            else if (Kind == PlaceKind.Lodging)
                Kind = PlaceKind.Visit;
        }
    }

    /// <summary>Place to visit (with a number and "visited").</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsVisit => Kind == PlaceKind.Visit;

    /// <summary>Airport or station (metro, bus, train).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsTransport => Kind is PlaceKind.Airport or PlaceKind.Metro or PlaceKind.Bus or PlaceKind.Train;

    /// <summary>O check-in mudou: o check-out nunca é antes dele, e sem check-in não há check-out.</summary>
    public void FixStay()
    {
        if (Date is not { } from)
            EndDate = null;
        else if (EndDate is not { } to || to < from)
            EndDate = from;
    }

    /// <summary>
    /// Se é o alojamento desse dia. No dia em que se muda de alojamento (por exemplo, Roma 1–3 e
    /// Paris 3–6) contam os dois.
    /// </summary>
    public bool StaysOn(DateOnly day) =>
        IsLodging && Date is { } from && from <= day && day <= (EndDate ?? from);

    /// <summary>
    /// O número de cada local, igual na lista, no mapa e no "Dia a dia". Só têm número (1, 2, 3…) as
    /// visitas marcadas no mapa; o alojamento, os transportes e o que não está no mapa ficam com <c>null</c>.
    /// </summary>
    public static int?[] Numbers(IReadOnlyList<PlanPlaceDto> places)
    {
        var numbers = new int?[places.Count];
        var next = 1;
        for (var i = 0; i < places.Count; i++)
            numbers[i] = places[i] is { IsVisit: true, HasLocation: true } ? next++ : null;
        return numbers;
    }
}

public sealed class PlanBookingDto
{
    /// <summary>O id da reserva, dado pelo servidor ao guardar.</summary>
    public Guid? Id { get; set; }

    public BookingType Type { get; set; } = BookingType.Flight;
    public string Name { get; set; } = "";
    public DateOnly? Date { get; set; }
    public string? Reference { get; set; }
    public string? Url { get; set; }
    public string? Notes { get; set; }

    /// <summary>Custo da reserva, na moeda da viagem. Conta no orçamento automaticamente.</summary>
    public decimal? Cost { get; set; }

    /// <summary>O nome de utilizador de quem a pagou. Só conta com custo.</summary>
    public string? PaidBy { get; set; }

    /// <summary>Por quem se divide (nomes de utilizador). Vazia: é só de quem pagou.</summary>
    public List<string> SplitBetween { get; set; } = [];

    /// <summary>A categoria do orçamento onde conta o custo desta reserva.</summary>
    public static ExpenseCategory BudgetCategory(BookingType type) => type switch
    {
        BookingType.Flight => ExpenseCategory.Flights,
        BookingType.Transport => ExpenseCategory.Transport,
        BookingType.Activity => ExpenseCategory.Activities,
        _ => ExpenseCategory.Other,
    };
}

public sealed class PlanDayDto
{
    public DateOnly Date { get; set; }
    public string? Place { get; set; }
    public string? Notes { get; set; }
}

public sealed class PlanTaskDto
{
    /// <summary>O id da tarefa, dado pelo servidor ao guardar.</summary>
    public Guid? Id { get; set; }

    public string Text { get; set; } = "";
    public bool Done { get; set; }

    /// <summary>Até quando deve estar feita (opcional).</summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>O nome de utilizador de quem a vai fazer (opcional): alguém da viagem.</summary>
    public string? AssignedTo { get; set; }

    /// <summary>O prazo já passou e ainda não está feita.</summary>
    public bool IsLate(DateOnly today) => !Done && DueDate < today;
}

/// <summary>As despesas e o orçamento de uma viagem.</summary>
/// <param name="People">Quem participa na viagem: o dono e as pessoas adicionadas.</param>
public sealed record TripExpensesDto(IReadOnlyList<BudgetDto> Budget, IReadOnlyList<ExpenseDto> Expenses, IReadOnlyList<PersonDto> People)
{
    /// <summary>Quem já saiu da viagem (ou apagou a conta) mas ainda está nas contas.</summary>
    public IReadOnlyList<PersonDto> Former { get; init; } = [];

    /// <summary>As contas de cada pessoa: despesas, reservas e alojamento que dizem quem pagou.</summary>
    public IReadOnlyList<BalanceDto> Balances { get; init; } = [];

    /// <summary>Quem deve pagar a quem para ficarem todos a zero.</summary>
    public IReadOnlyList<DebtDto> Debts { get; init; } = [];

    /// <summary>Os pagamentos entre pessoas já registados, do mais recente para o mais antigo.</summary>
    public IReadOnlyList<PaymentDto> Payments { get; init; } = [];

    /// <summary>O nome de alguém que está nas contas.</summary>
    public string NameOf(string? username) =>
        People.Concat(Former).FirstOrDefault(p => p.Username == username)?.Name ?? username ?? "";

    /// <summary>
    /// Gasto por categoria: as despesas, mais as reservas (na categoria do tipo) e os alojamentos do
    /// plano. Só as categorias com valor. As despesas sem taxa de câmbio não entram.
    /// </summary>
    public List<CategoryAmountDto> SpentByCategory(VacationPlanDto plan) =>
        Expenses.Select(e => (e.Category, Amount: e.Converted ?? 0))
            .Concat(plan.Bookings.Select(b => (Category: PlanBookingDto.BudgetCategory(b.Type), Amount: b.Cost ?? 0)))
            .Concat(plan.Lodgings.Select(l => (Category: ExpenseCategory.Lodging, Amount: l.Cost ?? 0)))
            .Where(x => x.Amount > 0)
            .GroupBy(x => x.Category)
            .Select(g => new CategoryAmountDto(g.Key, g.Sum(x => x.Amount)))
            .OrderBy(x => x.Category)
            .ToList();
}

/// <summary>Quanto se conta gastar numa categoria, na moeda da viagem.</summary>
public sealed record BudgetDto(ExpenseCategory Category, decimal Amount, string? Notes);

/// <summary>Uma taxa de câmbio de referência e o dia a que diz respeito.</summary>
public sealed record ExchangeRateDto(decimal Rate, DateOnly Date);

/// <param name="Rate">Quanto vale uma unidade de <paramref name="Currency"/> na moeda da viagem.</param>
/// <param name="Converted">O valor na moeda da viagem, ou null se faltar a taxa.</param>
public sealed record ExpenseDto(
    Guid Id,
    ExpenseCategory Category,
    string? Description,
    decimal Amount,
    string Currency,
    decimal? Rate,
    decimal? Converted,
    DateOnly? Date,
    PersonDto? PaidBy)
{
    /// <summary>Por quem se divide (nomes de utilizador). Vazia: é só de quem pagou.</summary>
    public IReadOnlyList<string> SplitBetween { get; init; } = [];
}

/// <param name="Paid">O que pagou.</param>
/// <param name="Share">O que lhe cabe.</param>
/// <param name="Balance">Positivo: tem a receber. Negativo: deve.</param>
public sealed record BalanceDto(PersonDto Person, decimal Paid, decimal Share, decimal Balance);

public sealed record DebtDto(PersonDto From, PersonDto To, decimal Amount);

/// <summary>Dinheiro que uma pessoa deu a outra para acertar contas, na moeda da viagem.</summary>
public sealed record PaymentDto(Guid Id, PersonDto From, PersonDto To, decimal Amount, DateOnly Date);

/// <param name="From">O nome de utilizador de quem pagou.</param>
/// <param name="To">O nome de utilizador de quem recebeu.</param>
public sealed record SavePaymentRequest(string From, string To, decimal Amount, DateOnly Date);

/// <param name="PaidBy">O nome de utilizador de quem pagou (opcional).</param>
/// <param name="SplitBetween">Por quem se divide, em partes iguais. Sem ninguém, é só de quem pagou.</param>
public sealed record SaveExpenseRequest(
    ExpenseCategory Category,
    string? Description,
    decimal Amount,
    string Currency,
    decimal? Rate = null,
    DateOnly? Date = null,
    string? PaidBy = null,
    IReadOnlyList<string>? SplitBetween = null);

public sealed record SaveBudgetRequest(decimal? Amount, string? Notes = null);

/// <summary>Resumo de uma viagem, para a página "As minhas viagens" (todas, de todos os anos).</summary>
public sealed record VacationSummaryDto(
    Guid Id,
    string Title,
    DateOnly StartDate,
    DateOnly EndDate,
    int Workdays,
    string? Destination,
    int Bookings,
    int Places,
    int PlacesVisited,
    int Tasks,
    int TasksDone,
    decimal Planned,
    decimal Spent,
    IReadOnlyList<MapPointDto>? Points = null,
    TripRole Role = TripRole.Owner,
    PersonDto? Owner = null,
    int People = 0,
    bool IsPublic = false,
    string Currency = Currencies.Default,
    CoverDto? Cover = null,
    Landscape Landscape = Landscape.Countryside,
    string? CountryCode = null)
{
    /// <summary>Someone else's trip that I was added to.</summary>
    public bool IsShared => Role is TripRole.Editor or TripRole.Viewer;

    /// <summary>Can change the plan (owner or added with "can edit").</summary>
    public bool CanEdit => Role is TripRole.Owner or TripRole.Editor;
}

/// <summary>A conta com sessão iniciada.</summary>
public sealed record AccountDto(string Name, string Email, string? Username = null, bool EmailConfirmed = true,
    string? Bio = null, string? CountryCode = null, string? AvatarUrl = null)
{
    public PrivacyDto Privacy { get; init; } = new();

    /// <summary>Quantas pessoas pediram para me seguir e esperam resposta.</summary>
    public int FollowRequests { get; init; }
}

/// <summary>
/// Opções de privacidade. "Pessoas de confiança" são as que o próprio adicionou às suas viagens. Ser
/// adicionado por alguém não conta, porque qualquer desconhecido o pode fazer.
/// </summary>
/// <param name="PrivateProfile">Só os seguidores aceites e as pessoas de confiança veem a biografia, o país, as publicações e as viagens públicas.</param>
/// <param name="HideFromEmailSearch">Não aparecer a quem procura pelo email.</param>
/// <param name="OnlyTrustedCanAdd">Só as pessoas de confiança me podem adicionar a viagens.</param>
public sealed record PrivacyDto(bool PrivateProfile = false, bool HideFromEmailSearch = false, bool OnlyTrustedCanAdd = false);

/// <summary>
/// Quem tem a sessão iniciada. O Triply.Web pergunta isto à API em cada página, para saber quem
/// é o utilizador sem ter acesso à base de dados.
/// </summary>
public sealed record SessionDto(Guid UserId, string Username, string Name, string Email);

/// <summary>Criar conta. O código de convite só é pedido se o servidor tiver um configurado.</summary>
public sealed record RegisterRequest(string Name, string Email, string Password, string? Username = null, string? InviteCode = null);

/// <summary>Iniciar sessão com email ou nome de utilizador.</summary>
public sealed record LoginRequest(string Login, string Password, bool RememberMe = true);

/// <summary>Mudar a biografia e o país do perfil (vazio: apaga).</summary>
public sealed record UpdateProfileRequest(string? Bio, string? CountryCode);

/// <summary>
/// O perfil de alguém, como quem pede o vê. Nunca inclui o email. Se <paramref name="IsHidden"/>, o
/// perfil é privado e só traz o nome, o nome de utilizador e a fotografia.
/// </summary>
public sealed record ProfileDto(
    string Username,
    string Name,
    string? Bio,
    string? CountryCode,
    DateOnly? MemberSince,
    int PublicTrips,
    bool IsMe,
    string? AvatarUrl = null,
    bool IsPrivate = false,
    bool IsHidden = false,
    int Posts = 0,
    int Followers = 0,
    int Following = 0,
    FollowState Follow = FollowState.None);

/// <summary>Se sigo alguém: não, à espera que aceite o pedido, ou sim.</summary>
public enum FollowState { None, Requested, Following }

/// <summary>Como ficou, depois de seguir ou deixar de seguir.</summary>
public sealed record FollowDto(FollowState State);

/// <summary>Uma página de pessoas. <see cref="HasMore"/>: há mais para carregar.</summary>
public sealed record PeoplePageDto(IReadOnlyList<PersonDto> People, bool HasMore);

/// <summary>Mudar de email: pede a password atual. Só muda depois de confirmado o email novo.</summary>
public sealed record ChangeEmailRequest(string NewEmail, string Password);

/// <summary>Pedir um email para escolher uma password nova.</summary>
public sealed record ForgotPasswordRequest(string Email);

/// <summary>Escolher uma password nova com o código do email.</summary>
public sealed record ResetPasswordRequest(Guid UserId, string Token, string Password);

/// <summary>Confirmar o email com o código do email.</summary>
public sealed record ConfirmEmailRequest(Guid UserId, string Token);

/// <summary>Como funciona o registo neste servidor.</summary>
public sealed record RegistrationOptionsDto(bool InviteCodeRequired);

/// <summary>Resposta de erro dos pedidos de autenticação: mensagens prontas a mostrar.</summary>
public sealed record AuthErrorDto(IReadOnlyList<string> Errors);

/// <summary>Change the user name (how other people find you to add you to a trip).</summary>
public sealed record ChangeUsernameRequest(string Username);

/// <summary>Outra pessoa, como os outros a veem: nome de utilizador, nome e fotografia (nunca o email).</summary>
public sealed record PersonDto(string Username, string Name, string? AvatarUrl = null);

/// <summary>Uma pessoa adicionada a uma viagem.</summary>
public sealed record TripMemberDto(string Username, string Name, bool CanEdit, string? AvatarUrl = null);

/// <summary>
/// Who sees a trip: public or private, the owner and the people added to it, and what I can do.
/// People who only see it because it is public do not get the list of people.
/// </summary>
public sealed record TripSharingDto(
    TripRole MyRole,
    bool IsPublic,
    PersonDto Owner,
    IReadOnlyList<TripMemberDto> Members)
{
    /// <summary>O dono tem o perfil privado: mesmo pública, a viagem só é vista pelos seguidores que aceitou e pelas pessoas de confiança dele.</summary>
    public bool OwnerIsPrivate { get; init; }

    public bool IsOwner => MyRole == TripRole.Owner;
    public bool CanEdit => MyRole is TripRole.Owner or TripRole.Editor;
}

/// <summary>Make a trip public or private.</summary>
public sealed record SetTripVisibilityRequest(bool IsPublic);

/// <summary>Add someone to a trip, by email or user name.</summary>
public sealed record AddTripMemberRequest(string Person, bool CanEdit);

/// <summary>Change what someone added to a trip can do.</summary>
public sealed record SetTripMemberRequest(bool CanEdit);

/// <summary>
/// A public trip on the feed: who went, where, the places for the map, the likes and the
/// newest comments.
/// </summary>
public sealed record FeedTripDto(
    Guid Id,
    string Title,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Destination,
    PersonDto Owner,
    bool IsMine,
    DateTime PublishedAtUtc,
    IReadOnlyList<PlanPlaceDto> Places,
    int Likes,
    bool LikedByMe,
    int CommentCount,
    IReadOnlyList<CommentDto> LatestComments,
    bool SavedByMe = false,
    CoverDto? Cover = null,
    Landscape Landscape = Landscape.Countryside,
    string? CountryCode = null)
{
    /// <summary>Places to visit (the numbered ones).</summary>
    public int VisitCount => Places.Count(p => p.IsVisit);
}

/// <summary>Uma página do feed. <see cref="HasMore"/>: há mais antigas para carregar.</summary>
public sealed record FeedPageDto(IReadOnlyList<FeedItemDto> Items, bool HasMore)
{
    [JsonIgnore] public IReadOnlyList<FeedTripDto> Trips => Items.Where(i => i.Trip is not null).Select(i => i.Trip!).ToList();
    [JsonIgnore] public IReadOnlyList<PostDto> Posts => Items.Where(i => i.Post is not null).Select(i => i.Post!).ToList();
}

/// <summary>Uma entrada do feed: uma viagem pública ou uma publicação (só uma das duas).</summary>
public sealed record FeedItemDto(FeedTripDto? Trip = null, PostDto? Post = null)
{
    [JsonIgnore] public Guid Id => Trip?.Id ?? Post?.Id ?? Guid.Empty;
}

/// <summary>Uma publicação, com os comentários mais recentes.</summary>
/// <param name="Trip">A viagem associada, ou null se não houver ou se quem pede não a puder ver.</param>
public sealed record PostDto(
    Guid Id,
    PersonDto Author,
    bool IsMine,
    string? Caption,
    IReadOnlyList<PhotoDto> Photos,
    PostTripDto? Trip,
    DateTime CreatedAtUtc,
    int Likes,
    bool LikedByMe,
    int CommentCount,
    IReadOnlyList<CommentDto> LatestComments,
    bool SavedByMe = false);

/// <summary>Uma fotografia: a versão grande, a pequena, e as dimensões da grande.</summary>
public sealed record PhotoDto(Guid Id, string Url, string ThumbnailUrl, int Width, int Height);

/// <summary>A viagem de que uma publicação fala.</summary>
public sealed record PostTripDto(Guid Id, string Title, bool IsMine);

/// <summary>Publicar fotografias já enviadas, por esta ordem.</summary>
public sealed record CreatePostRequest(string? Caption, Guid? TripId, IReadOnlyList<Guid> PhotoIds);

/// <summary>Quantas pessoas gostaram, e se eu gostei.</summary>
public sealed record LikesDto(int Likes, bool LikedByMe);

/// <summary>Um comentário. <see cref="CanDelete"/>: fui eu que o escrevi, ou a viagem ou publicação é minha.</summary>
public sealed record CommentDto(Guid Id, PersonDto Author, string Text, DateTime CreatedAtUtc, bool CanDelete);

/// <summary>Escrever um comentário.</summary>
public sealed record AddCommentRequest(string Text);

/// <summary>Change the display name.</summary>
public sealed record RenameAccountRequest(string Name);

/// <summary>Change the password (asks for the current one).</summary>
public sealed record ChangePasswordRequest(string Current, string Replacement);

/// <summary>Place you have been to, added by hand on the "Where I've been" map.</summary>
public sealed record VisitedPlaceDto(Guid Id, string Name, double Latitude, double Longitude, string? Country, int Year);

/// <summary>Request to add a place you have been to.</summary>
public sealed record SaveVisitedPlaceRequest(string Name, double Latitude, double Longitude, string? Country, int Year);

/// <summary>
/// Where a trip sits on the "Where I've been" map: one point per lodging (each city where
/// you slept) or, without lodging, the centre of the pinned places.
/// </summary>
public sealed record MapPointDto(string Name, double Latitude, double Longitude);

/// <summary>Amount spent in a budget category (includes booking costs).</summary>
public sealed record CategoryAmountDto(ExpenseCategory Category, decimal Amount);

/// <summary>User preferences (editable on the settings page).</summary>
public sealed class UserSettingsDto
{
    public int AnnualVacationDays { get; set; } = 22;
    public bool IncludeCarnival { get; set; }
    public string? MunicipalHolidayName { get; set; }
    public int? MunicipalHolidayMonth { get; set; }
    public int? MunicipalHolidayDay { get; set; }
}
