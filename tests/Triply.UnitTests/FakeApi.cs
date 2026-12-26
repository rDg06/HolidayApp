using Triply.Web.Client.Services;

namespace Triply.UnitTests;

/// <summary>Fake API with a trip to Rome (2–4 nov 2026), for the page tests.</summary>
public sealed class FakeApi(Guid tripId) : ICalendarApi
{
    /// <summary>Os dados da viagem (os testes podem mudá-los).</summary>
    public TripDto Trip { get; set; } = new(tripId, "Roma", Nov(2), Nov(4), "Roma", "IT", "EUR", null, null, TripRole.Owner, 0);

    /// <summary>O último pedido para criar ou mudar uma viagem.</summary>
    public SaveTripRequest? LastTrip { get; private set; }
    public bool TripDeleted { get; private set; }

    public string? CoverError { get; set; }
    public byte[]? UploadedCover { get; private set; }

    public async Task<TripDto> SetTripCoverAsync(Guid id, Stream image, CancellationToken ct = default)
    {
        if (CoverError is not null)
            throw new ApiException(CoverError);
        using var copy = new MemoryStream();
        await image.CopyToAsync(copy, ct);
        UploadedCover = copy.ToArray();
        return Trip = Trip with { Cover = new("/capa.webp", "/capa-s.webp") };
    }

    public Task<TripDto> RemoveTripCoverAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(Trip = Trip with { Cover = null });

    public Task<TripDto> SetTripLandscapeAsync(Guid id, Landscape? landscape, CancellationToken ct = default) =>
        Task.FromResult(Trip = Trip with { Landscape = landscape });

    public Task<TripDto> GetTripAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Trip);

    public Task<TripDto> CreateTripAsync(SaveTripRequest request, CancellationToken ct = default) => UpdateTripAsync(tripId, request, ct);

    public Task<TripDto> UpdateTripAsync(Guid id, SaveTripRequest request, CancellationToken ct = default)
    {
        LastTrip = request;
        Trip = new(id, request.Title, request.StartDate, request.EndDate, request.Destination, request.CountryCode, request.Currency,
            request.Description, request.Notes, Trip.Role, Trip.Version + 1, Trip.Cover, Trip.Landscape);
        return Task.FromResult(Trip);
    }

    public Task DeleteTripAsync(Guid id, CancellationToken ct = default)
    {
        TripDeleted = true;
        return Task.CompletedTask;
    }

    /// <summary>As despesas e o orçamento, como o servidor os tem.</summary>
    public TripExpensesDto Money { get; set; } = new([], [], [new PersonDto("ana", "Ana"), new PersonDto("rui", "Rui")]);
    public SaveExpenseRequest? LastExpense { get; private set; }
    public string? ExpenseError { get; set; }

    public Task<TripExpensesDto> GetExpensesAsync(Guid tripId, CancellationToken ct = default) => Task.FromResult(Money);

    public Task<TripExpensesDto> AddExpenseAsync(Guid tripId, SaveExpenseRequest request, CancellationToken ct = default)
    {
        if (ExpenseError is not null)
            throw new ApiException(ExpenseError);
        return Task.FromResult(Money = Money with { Expenses = [ToExpense(Guid.NewGuid(), request), .. Money.Expenses] });
    }

    public Task<TripExpensesDto> UpdateExpenseAsync(Guid tripId, Guid expenseId, SaveExpenseRequest request, CancellationToken ct = default) =>
        Task.FromResult(Money = Money with { Expenses = [.. Money.Expenses.Select(e => e.Id == expenseId ? ToExpense(expenseId, request) : e)] });

    public Task<TripExpensesDto> DeleteExpenseAsync(Guid tripId, Guid expenseId, CancellationToken ct = default) =>
        Task.FromResult(Money = Money with { Expenses = [.. Money.Expenses.Where(e => e.Id != expenseId)] });

    public Task<TripExpensesDto> SetBudgetAsync(Guid tripId, ExpenseCategory category, SaveBudgetRequest request, CancellationToken ct = default) =>
        Task.FromResult(Money = Money with
        {
            Budget = [.. Money.Budget.Where(b => b.Category != category), .. request.Amount is null && request.Notes is null ? [] : new[] { new BudgetDto(category, request.Amount ?? 0, request.Notes) }],
        });

    /// <summary>As taxas que o "servidor" conhece, por dia; sem nenhuma, é como se o serviço falhasse.</summary>
    public Dictionary<DateOnly, decimal> Rates { get; } = [];

    /// <summary>Se existir, a resposta da taxa espera por isto.</summary>
    public TaskCompletionSource? RateDelay { get; set; }

    public async Task<ExchangeRateDto?> GetExchangeRateAsync(string from, string to, DateOnly? date, CancellationToken ct = default)
    {
        if (RateDelay is not null)
            await RateDelay.Task;
        return date is { } day && Rates.TryGetValue(day, out var rate) ? new(rate, day) : null;
    }

    public Task<TripExpensesDto> FillRatesAsync(Guid tripId, CancellationToken ct = default) => Task.FromResult(Money = Money with
    {
        Expenses = [.. Money.Expenses.Select(e => e.Converted is null && e.Date is { } day && Rates.TryGetValue(day, out var rate) ? e with { Rate = rate, Converted = e.Amount * rate } : e)],
    });

    public SavePaymentRequest? LastPayment { get; private set; }

    public Task<TripExpensesDto> AddPaymentAsync(Guid tripId, SavePaymentRequest request, CancellationToken ct = default)
    {
        LastPayment = request;
        PersonDto Person(string name) => Money.People.Single(p => p.Username == name);
        return Task.FromResult(Money = Money with { Debts = [], Payments = [new(Guid.NewGuid(), Person(request.From), Person(request.To), request.Amount, request.Date)] });
    }

    public Task<TripExpensesDto> DeletePaymentAsync(Guid tripId, Guid paymentId, CancellationToken ct = default) =>
        Task.FromResult(Money = Money with { Payments = [.. Money.Payments.Where(p => p.Id != paymentId)] });

    private ExpenseDto ToExpense(Guid id, SaveExpenseRequest r)
    {
        LastExpense = r;
        return new(id, r.Category, r.Description, r.Amount, r.Currency, r.Rate, r.Currency == Trip.Currency ? r.Amount : r.Amount * r.Rate, r.Date,
            Money.People.FirstOrDefault(p => p.Username == r.PaidBy)) { SplitBetween = r.SplitBetween ?? [] };
    }

    public Task<VacationPlanDto> GetPlanAsync(Guid tripId, CancellationToken ct = default) =>
        Task.FromResult(new VacationPlanDto
        {
            Bookings =
            [
                new PlanBookingDto { Type = BookingType.Flight, Name = "Lisbon-Rome", Date = Nov(2), Reference = "TP832", Cost = 189.90m },
            ],
            Tasks = [new PlanTaskDto { Text = "Suitcases", Done = true }, new PlanTaskDto { Text = "Tickets" }],
            Places =
            [
                new PlanPlaceDto { Name = "Hotel Trevi", Kind = PlaceKind.Lodging, Date = Nov(3), EndDate = Nov(3), Reference = "TREVI9", Cost = 77m },
                new PlanPlaceDto { Name = "Hotel Roma", Kind = PlaceKind.Lodging, Date = Nov(2), EndDate = Nov(3), Latitude = 41.9, Longitude = 12.49 },
                new PlanPlaceDto { Name = "Colosseum", Date = Nov(3), Latitude = 41.89, Longitude = 12.49 },
                new PlanPlaceDto { Name = "Metro Colosseo", Kind = PlaceKind.Metro, Latitude = 41.891, Longitude = 12.4923 },
            ],
        });

    public Task<IReadOnlyList<HolidayDto>> GetHolidaysAsync(int year, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<IReadOnlyList<CalendarEventDto>> GetEventsAsync(int year, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<YearSummaryDto> GetSummaryAsync(int year, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<CalendarEventDto> CreateEventAsync(SaveCalendarEventRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<CalendarEventDto> UpdateEventAsync(Guid id, SaveCalendarEventRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task DeleteEventAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<IReadOnlyList<VacationSummaryDto>> GetVacationsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<VacationSummaryDto>>(
        [
            // 2–6 nov 2026: 5 days, 4 working (holiday or bridge aside); 3 places to visit, 1 visited
            new VacationSummaryDto(tripId, "Roma", Nov(2), Nov(6), 4, "Roma", 2, 3, 1, 2, 1, 500m, 557.90m),
            .. MoreVacations,
        ]);
    public Task<VacationPlanDto> SavePlanAsync(Guid tripId, VacationPlanDto plan, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<UserSettingsDto> GetSettingsAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public Task<UserSettingsDto> SaveSettingsAsync(UserSettingsDto settings, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Signed-in account.</summary>
    public AccountDto? Me { get; set; }

    public Task<AccountDto> ChangeUsernameAsync(string username, CancellationToken ct = default)
    {
        Me = Me! with { Username = username.Trim().TrimStart('@').ToLowerInvariant() };
        return Task.FromResult(Me);
    }

    /// <summary>Who sees the trip: by default mine, private, nobody added (tests can change it).</summary>
    public TripSharingDto Sharing { get; set; } = new(TripRole.Owner, false, new PersonDto("ana", "Ana"), []);

    /// <summary>Trips on the feed (tests can change the list).</summary>
    public List<FeedTripDto> FeedTrips { get; } = [];

    /// <summary>Trips per feed page (tests can make it small to try "Show older trips").</summary>
    public int FeedPageSize { get; set; } = 10;

    /// <summary>Comments by trip, as the server has them.</summary>
    public Dictionary<Guid, List<CommentDto>> Comments { get; } = [];

    /// <summary>Last like sent (trip, liked), and whether the server refuses it.</summary>
    public (Guid Trip, bool Like)? LastLike { get; private set; }
    public bool FailLikes { get; set; }

    /// <summary>Extra trips on "Vacations" (e.g. ones friends added me to).</summary>
    public List<VacationSummaryDto> MoreVacations { get; } = [];

    public Task<TripSharingDto> GetSharingAsync(Guid tripId, CancellationToken ct = default) => Task.FromResult(Sharing);

    public Task<TripSharingDto> SetTripPublicAsync(Guid tripId, bool isPublic, CancellationToken ct = default)
    {
        Sharing = Sharing with { IsPublic = isPublic };
        return Task.FromResult(Sharing);
    }

    public Task<TripSharingDto> AddTripMemberAsync(Guid tripId, string person, bool canEdit, CancellationToken ct = default)
    {
        if (person.Contains("nobody"))
            throw new ApiException("Não há nenhuma conta com esse email ou nome de utilizador.");
        var username = person.Split('@')[0].TrimStart('@');
        Sharing = Sharing with { Members = [.. Sharing.Members, new TripMemberDto(username, username.ToUpperInvariant()[..1] + username[1..], canEdit)] };
        return Task.FromResult(Sharing);
    }

    public Task<TripSharingDto> SetTripMemberAsync(Guid tripId, string username, bool canEdit, CancellationToken ct = default)
    {
        Sharing = Sharing with { Members = Sharing.Members.Select(m => m.Username == username ? m with { CanEdit = canEdit } : m).ToList() };
        return Task.FromResult(Sharing);
    }

    public Task RemoveTripMemberAsync(Guid tripId, string username, CancellationToken ct = default)
    {
        Sharing = Sharing with { Members = Sharing.Members.Where(m => m.Username != username).ToList() };
        return Task.CompletedTask;
    }

    /// <summary>Perfis que existem, por nome de utilizador.</summary>
    public Dictionary<string, ProfileDto> Profiles { get; } = [];

    public Task<ProfileDto?> GetProfileAsync(string username, CancellationToken ct = default) =>
        Task.FromResult(Profiles.GetValueOrDefault(username));

    /// <summary>Quem eu sigo, quem me segue e quem pediu para me seguir.</summary>
    public HashSet<string> Following { get; } = [];
    public List<PersonDto> Followers { get; } = [];
    public List<PersonDto> FollowRequests { get; } = [];

    /// <summary>Se definido, seguir falha com esta mensagem.</summary>
    public string? FollowError { get; set; }

    public Task<FollowDto> SetFollowAsync(string username, bool follow, CancellationToken ct = default)
    {
        if (FollowError is not null)
            throw new ApiException(FollowError);
        var profile = Profiles[username];
        var state = !follow ? FollowState.None : profile.IsPrivate ? FollowState.Requested : FollowState.Following;
        if (state == FollowState.Following)
            Following.Add(username);
        else
            Following.Remove(username);
        Profiles[username] = profile with { Follow = state, Followers = state == FollowState.Following ? 1 : 0 };
        return Task.FromResult(new FollowDto(state));
    }

    /// <summary>Duas pessoas por página, para experimentar o "Ver mais".</summary>
    private static Task<PeoplePageDto> Page(IEnumerable<PersonDto> people, int skip) =>
        Task.FromResult(new PeoplePageDto(people.Skip(skip).Take(2).ToList(), people.Count() > skip + 2));

    public Task<PeoplePageDto> GetFollowersAsync(string username, int skip, CancellationToken ct = default) => Page(Followers, skip);
    public Task<PeoplePageDto> GetFollowingAsync(string username, int skip, CancellationToken ct = default) =>
        Page(Following.Select(f => new PersonDto(f, f)), skip);
    public Task<PeoplePageDto> GetFollowRequestsAsync(int skip, CancellationToken ct = default) => Page(FollowRequests, skip);

    public Task AcceptFollowerAsync(string username, CancellationToken ct = default)
    {
        var person = FollowRequests.Single(p => p.Username == username);
        FollowRequests.Remove(person);
        Followers.Add(person);
        return Task.CompletedTask;
    }

    public Task RemoveFollowerAsync(string username, CancellationToken ct = default)
    {
        FollowRequests.RemoveAll(p => p.Username == username);
        Followers.RemoveAll(p => p.Username == username);
        return Task.CompletedTask;
    }

    public Task<AccountDto> UpdatePrivacyAsync(PrivacyDto privacy, CancellationToken ct = default) =>
        Task.FromResult(Me = Me! with { Privacy = privacy });

    /// <summary>Se definido, enviar a fotografia falha com esta mensagem.</summary>
    public string? AvatarError { get; set; }
    public byte[]? UploadedAvatar { get; private set; }

    public async Task<AccountDto> SetAvatarAsync(Stream image, CancellationToken ct = default)
    {
        if (AvatarError is not null)
            throw new ApiException(AvatarError);
        using var copy = new MemoryStream();
        await image.CopyToAsync(copy, ct);
        UploadedAvatar = copy.ToArray();
        return Me = Me! with { AvatarUrl = "/api/files/avatars/new.webp" };
    }

    public Task<AccountDto> RemoveAvatarAsync(CancellationToken ct = default) =>
        Task.FromResult(Me = Me! with { AvatarUrl = null });

    public Task<AccountDto> UpdateProfileAsync(UpdateProfileRequest request, CancellationToken ct = default)
    {
        Me = Me! with
        {
            Bio = string.IsNullOrWhiteSpace(request.Bio) ? null : request.Bio.Trim(),
            CountryCode = string.IsNullOrWhiteSpace(request.CountryCode) ? null : request.CountryCode,
        };
        return Task.FromResult(Me);
    }

    public Task<FeedPageDto> GetFeedAsync(int skip, string? username = null, bool following = false, CancellationToken ct = default)
    {
        bool Shown(string owner) => (username is null || owner == username) && (!following || Following.Contains(owner));
        var items = Posts.Where(p => Shown(p.Author.Username)).Select(p => new FeedItemDto(Post: p))
            .Concat(FeedTrips.Where(t => Shown(t.Owner.Username)).Select(t => new FeedItemDto(t))).ToList();
        return Task.FromResult(new FeedPageDto(items.Skip(skip).Take(FeedPageSize).ToList(), items.Count > skip + FeedPageSize));
    }

    /// <summary>O que guardei, do mais recente para o mais antigo.</summary>
    public List<(FeedKind Kind, Guid Id)> Saved { get; } = [];
    public bool FailSaves { get; set; }

    public Task<FeedPageDto> GetSavedAsync(int skip, CancellationToken ct = default)
    {
        var items = Saved.Select(s => s.Kind == FeedKind.Post
            ? new FeedItemDto(Post: Posts.Single(p => p.Id == s.Id) with { SavedByMe = true })
            : new FeedItemDto(FeedTrips.Single(t => t.Id == s.Id) with { SavedByMe = true })).ToList();
        return Task.FromResult(new FeedPageDto(items.Skip(skip).Take(FeedPageSize).ToList(), items.Count > skip + FeedPageSize));
    }

    public Task SetSavedAsync(FeedKind kind, Guid id, bool saved, CancellationToken ct = default)
    {
        if (FailSaves)
            throw new ApiException("Sem ligação.");
        Saved.Remove((kind, id));
        if (saved)
            Saved.Insert(0, (kind, id));
        return Task.CompletedTask;
    }

    public Task<LikesDto> SetLikeAsync(FeedKind kind, Guid tripId, bool like, CancellationToken ct = default)
    {
        if (FailLikes)
            throw new ApiException("Sem ligação.");
        LastLike = (tripId, like);
        var (likes, mine) = kind == FeedKind.Post
            ? Posts.Where(p => p.Id == tripId).Select(p => (p.Likes, p.LikedByMe)).Single()
            : FeedTrips.Where(t => t.Id == tripId).Select(t => (t.Likes, t.LikedByMe)).Single();
        var others = likes - (mine ? 1 : 0);
        return Task.FromResult(new LikesDto(others + (like ? 1 : 0), like));
    }

    public Task<IReadOnlyList<CommentDto>> GetCommentsAsync(FeedKind kind, Guid tripId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CommentDto>>(Comments.GetValueOrDefault(tripId)?.ToList() ?? []);

    public Task<CommentDto> AddCommentAsync(FeedKind kind, Guid tripId, string text, CancellationToken ct = default)
    {
        var comment = new CommentDto(Guid.NewGuid(), new PersonDto("ana", "Ana"), text, DateTime.UtcNow, true);
        (Comments.TryGetValue(tripId, out var list) ? list : Comments[tripId] = []).Add(comment);
        return Task.FromResult(comment);
    }

    public Task DeleteCommentAsync(FeedKind kind, Guid tripId, Guid commentId, CancellationToken ct = default)
    {
        Comments.GetValueOrDefault(tripId)?.RemoveAll(c => c.Id == commentId);
        return Task.CompletedTask;
    }

    /// <summary>Publicações que existem. No feed falso aparecem antes das viagens.</summary>
    public List<PostDto> Posts { get; } = [];

    /// <summary>Quantas fotografias já se enviaram; se definido, a mensagem com que o envio falha.</summary>
    public int UploadedPhotos { get; private set; }
    public string? PhotoError { get; set; }
    public List<Guid> DeletedDrafts { get; } = [];
    public CreatePostRequest? CreatedPost { get; private set; }

    public Task<PhotoDto> UploadPhotoAsync(Stream image, CancellationToken ct = default)
    {
        if (PhotoError is not null)
            throw new ApiException(PhotoError);
        var n = ++UploadedPhotos;
        return Task.FromResult(new PhotoDto(Guid.NewGuid(), $"/p{n}.webp", $"/p{n}-s.webp", 1600, 1200));
    }

    public Task DeletePhotoDraftAsync(Guid id, CancellationToken ct = default)
    {
        DeletedDrafts.Add(id);
        return Task.CompletedTask;
    }

    public Task<PostDto> CreatePostAsync(CreatePostRequest request, CancellationToken ct = default)
    {
        CreatedPost = request;
        return Task.FromResult(new PostDto(Guid.NewGuid(), new PersonDto("ana", "Ana"), true, request.Caption, [], null, DateTime.UtcNow, 0, false, 0, []));
    }

    public Task<PostDto?> GetPostAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Posts.FirstOrDefault(p => p.Id == id));

    public Task DeletePostAsync(Guid id, CancellationToken ct = default)
    {
        Posts.RemoveAll(p => p.Id == id);
        return Task.CompletedTask;
    }

    public bool MeDeleted { get; private set; }

    public Task<AccountDto?> GetMeAsync(CancellationToken ct = default) => Task.FromResult(Me);

    /// <summary>Quantas vezes se pediu outro link de confirmação.</summary>
    public int ConfirmationEmails { get; private set; }

    public Task SendConfirmationEmailAsync(CancellationToken ct = default)
    {
        ConfirmationEmails++;
        return Task.CompletedTask;
    }

    public Task DeleteMeAsync(CancellationToken ct = default)
    {
        MeDeleted = true;
        return Task.CompletedTask;
    }

    public Task<AccountDto> RenameMeAsync(string name, CancellationToken ct = default)
    {
        Me = Me! with { Name = name.Trim() };
        return Task.FromResult(Me);
    }

    /// <summary>Last new password asked for (null if never).</summary>
    public string? ChangedPassword { get; private set; }

    public Task ChangePasswordAsync(string current, string replacement, CancellationToken ct = default)
    {
        if (current != "right-current")
            throw new ApiException("The current password is wrong.");
        ChangedPassword = replacement;
        return Task.CompletedTask;
    }

    /// <summary>Places added by hand (tests can change the list).</summary>
    public List<VisitedPlaceDto> Visited { get; } = [];

    public Task<IReadOnlyList<VisitedPlaceDto>> GetVisitedPlacesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<VisitedPlaceDto>>(Visited.ToList());

    public Task<VisitedPlaceDto> AddVisitedPlaceAsync(SaveVisitedPlaceRequest request, CancellationToken ct = default)
    {
        var place = new VisitedPlaceDto(Guid.NewGuid(), request.Name, request.Latitude, request.Longitude, request.Country, request.Year);
        Visited.Add(place);
        return Task.FromResult(place);
    }

    public Task DeleteVisitedPlaceAsync(Guid id, CancellationToken ct = default)
    {
        Visited.RemoveAll(p => p.Id == id);
        return Task.CompletedTask;
    }

    private static DateOnly Nov(int day) => new(2026, 11, day);
}
