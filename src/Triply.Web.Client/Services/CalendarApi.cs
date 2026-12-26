using System.Net.Http.Json;
using Triply.Application;

namespace Triply.Web.Client.Services;

public sealed class CalendarApi(HttpClient http) : ICalendarApi
{
    public async Task<IReadOnlyList<HolidayDto>> GetHolidaysAsync(int year, CancellationToken ct = default) =>
        await GetAsync<List<HolidayDto>>($"api/calendar/{year}/holidays", ct);

    public async Task<IReadOnlyList<CalendarEventDto>> GetEventsAsync(int year, CancellationToken ct = default) =>
        await GetAsync<List<CalendarEventDto>>($"api/events?year={year}", ct);

    public Task<YearSummaryDto> GetSummaryAsync(int year, CancellationToken ct = default) =>
        GetAsync<YearSummaryDto>($"api/calendar/{year}/summary", ct);

    public Task<CalendarEventDto> CreateEventAsync(SaveCalendarEventRequest request, CancellationToken ct = default) =>
        SendAsync<SaveCalendarEventRequest, CalendarEventDto>(HttpMethod.Post, "api/events", request, ct);

    public Task<CalendarEventDto> UpdateEventAsync(Guid id, SaveCalendarEventRequest request, CancellationToken ct = default) =>
        SendAsync<SaveCalendarEventRequest, CalendarEventDto>(HttpMethod.Put, $"api/events/{id}", request, ct);

    public async Task DeleteEventAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/events/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    public Task<TripDto> GetTripAsync(Guid id, CancellationToken ct = default) =>
        GetAsync<TripDto>($"api/trips/{id}", ct);

    public Task<TripDto> CreateTripAsync(SaveTripRequest request, CancellationToken ct = default) =>
        SendAsync<SaveTripRequest, TripDto>(HttpMethod.Post, "api/trips", request, ct);

    public Task<TripDto> UpdateTripAsync(Guid id, SaveTripRequest request, CancellationToken ct = default) =>
        SendAsync<SaveTripRequest, TripDto>(HttpMethod.Put, $"api/trips/{id}", request, ct);

    public async Task<TripDto> SetTripCoverAsync(Guid id, Stream image, CancellationToken ct = default)
    {
        using var content = new StreamContent(image);
        content.Headers.ContentType = new("application/octet-stream"); // a API descobre o formato pelo conteúdo
        using var response = await http.PutAsync($"api/trips/{id}/cover", content, ct);
        return await ReadAsync<TripDto>(response, ct);
    }

    public async Task<TripDto> RemoveTripCoverAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/trips/{id}/cover", ct);
        return await ReadAsync<TripDto>(response, ct);
    }

    public Task<TripDto> SetTripLandscapeAsync(Guid id, Landscape? landscape, CancellationToken ct = default) =>
        SendAsync<SetLandscapeRequest, TripDto>(HttpMethod.Put, $"api/trips/{id}/landscape", new(landscape), ct);

    public async Task DeleteTripAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/trips/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task<IReadOnlyList<VacationSummaryDto>> GetVacationsAsync(CancellationToken ct = default) =>
        await GetAsync<List<VacationSummaryDto>>("api/trips", ct);

    public Task<VacationPlanDto> GetPlanAsync(Guid tripId, CancellationToken ct = default) =>
        GetAsync<VacationPlanDto>($"api/trips/{tripId}/plan", ct);

    public Task<VacationPlanDto> SavePlanAsync(Guid tripId, VacationPlanDto plan, CancellationToken ct = default) =>
        SendAsync<VacationPlanDto, VacationPlanDto>(HttpMethod.Put, $"api/trips/{tripId}/plan", plan, ct);

    public Task<UserSettingsDto> GetSettingsAsync(CancellationToken ct = default) =>
        GetAsync<UserSettingsDto>("api/settings", ct);

    public Task<UserSettingsDto> SaveSettingsAsync(UserSettingsDto settings, CancellationToken ct = default) =>
        SendAsync<UserSettingsDto, UserSettingsDto>(HttpMethod.Put, "api/settings", settings, ct);

    public async Task<IReadOnlyList<VisitedPlaceDto>> GetVisitedPlacesAsync(CancellationToken ct = default) =>
        await GetAsync<List<VisitedPlaceDto>>("api/visited", ct);

    public Task<VisitedPlaceDto> AddVisitedPlaceAsync(SaveVisitedPlaceRequest request, CancellationToken ct = default) =>
        SendAsync<SaveVisitedPlaceRequest, VisitedPlaceDto>(HttpMethod.Post, "api/visited", request, ct);

    public async Task DeleteVisitedPlaceAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/visited/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task<AccountDto?> GetMeAsync(CancellationToken ct = default)
    {
        using var response = await http.GetAsync("api/me", ct);
        if (response.StatusCode is System.Net.HttpStatusCode.NoContent or System.Net.HttpStatusCode.NotFound)
            return null;
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<AccountDto>(ct);
    }

    public Task<AccountDto> ChangeUsernameAsync(string username, CancellationToken ct = default) =>
        SendAsync<ChangeUsernameRequest, AccountDto>(HttpMethod.Put, "api/me/username", new ChangeUsernameRequest(username), ct);

    public Task<TripSharingDto> GetSharingAsync(Guid tripId, CancellationToken ct = default) =>
        GetAsync<TripSharingDto>($"api/trips/{tripId}/sharing", ct);

    public Task<TripSharingDto> SetTripPublicAsync(Guid tripId, bool isPublic, CancellationToken ct = default) =>
        SendAsync<SetTripVisibilityRequest, TripSharingDto>(HttpMethod.Put, $"api/trips/{tripId}/sharing", new SetTripVisibilityRequest(isPublic), ct);

    public Task<TripSharingDto> AddTripMemberAsync(Guid tripId, string person, bool canEdit, CancellationToken ct = default) =>
        SendAsync<AddTripMemberRequest, TripSharingDto>(HttpMethod.Post, $"api/trips/{tripId}/sharing/members", new AddTripMemberRequest(person, canEdit), ct);

    public Task<TripSharingDto> SetTripMemberAsync(Guid tripId, string username, bool canEdit, CancellationToken ct = default) =>
        SendAsync<SetTripMemberRequest, TripSharingDto>(HttpMethod.Put,
            $"api/trips/{tripId}/sharing/members/{Uri.EscapeDataString(username)}", new SetTripMemberRequest(canEdit), ct);

    public async Task RemoveTripMemberAsync(Guid tripId, string username, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/trips/{tripId}/sharing/members/{Uri.EscapeDataString(username)}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    public Task<FeedPageDto> GetFeedAsync(int skip, string? username = null, bool following = false, CancellationToken ct = default) =>
        GetAsync<FeedPageDto>($"api/feed?skip={skip}" + (username is null ? "" : $"&user={Uri.EscapeDataString(username)}")
            + (following ? "&following=true" : ""), ct);

    private static string ProfileUrl(string username) => $"api/profiles/{Uri.EscapeDataString(username)}";

    public async Task<FollowDto> SetFollowAsync(string username, bool follow, CancellationToken ct = default)
    {
        var url = $"{ProfileUrl(username)}/follow";
        using var response = follow ? await http.PutAsync(url, null, ct) : await http.DeleteAsync(url, ct);
        return await ReadAsync<FollowDto>(response, ct);
    }

    public Task<PeoplePageDto> GetFollowersAsync(string username, int skip, CancellationToken ct = default) =>
        GetAsync<PeoplePageDto>($"{ProfileUrl(username)}/followers?skip={skip}", ct);

    public Task<PeoplePageDto> GetFollowingAsync(string username, int skip, CancellationToken ct = default) =>
        GetAsync<PeoplePageDto>($"{ProfileUrl(username)}/following?skip={skip}", ct);

    public Task<PeoplePageDto> GetFollowRequestsAsync(int skip, CancellationToken ct = default) =>
        GetAsync<PeoplePageDto>($"api/me/follow-requests?skip={skip}", ct);

    public async Task AcceptFollowerAsync(string username, CancellationToken ct = default)
    {
        using var response = await http.PutAsync($"api/me/followers/{Uri.EscapeDataString(username)}", null, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public Task RemoveFollowerAsync(string username, CancellationToken ct = default) =>
        DeleteAsync($"api/me/followers/{Uri.EscapeDataString(username)}", ct);

    public async Task<ProfileDto?> GetProfileAsync(string username, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"api/profiles/{Uri.EscapeDataString(username)}", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ProfileDto>(ct);
    }

    public Task<AccountDto> UpdateProfileAsync(UpdateProfileRequest request, CancellationToken ct = default) =>
        SendAsync<UpdateProfileRequest, AccountDto>(HttpMethod.Put, "api/me/profile", request, ct);

    public Task<AccountDto> UpdatePrivacyAsync(PrivacyDto privacy, CancellationToken ct = default) =>
        SendAsync<PrivacyDto, AccountDto>(HttpMethod.Put, "api/me/privacy", privacy, ct);

    public async Task<AccountDto> SetAvatarAsync(Stream image, CancellationToken ct = default)
    {
        using var content = new StreamContent(image);
        content.Headers.ContentType = new("application/octet-stream"); // a API descobre o formato pelo conteúdo
        using var response = await http.PutAsync("api/me/avatar", content, ct);
        return await ReadAsync<AccountDto>(response, ct);
    }

    public async Task<AccountDto> RemoveAvatarAsync(CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync("api/me/avatar", ct);
        return await ReadAsync<AccountDto>(response, ct);
    }

    /// <summary>As viagens e as publicações têm as mesmas rotas para gostos e comentários.</summary>
    private static string FeedUrl(FeedKind kind, Guid id) => kind == FeedKind.Post ? $"api/posts/{id}" : $"api/trips/{id}";

    public Task<FeedPageDto> GetSavedAsync(int skip, CancellationToken ct = default) =>
        GetAsync<FeedPageDto>($"api/saved?skip={skip}", ct);

    public async Task SetSavedAsync(FeedKind kind, Guid id, bool saved, CancellationToken ct = default)
    {
        var url = $"{FeedUrl(kind, id)}/save";
        using var response = saved ? await http.PutAsync(url, null, ct) : await http.DeleteAsync(url, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task<LikesDto> SetLikeAsync(FeedKind kind, Guid id, bool like, CancellationToken ct = default)
    {
        var url = $"{FeedUrl(kind, id)}/like";
        using var response = like ? await http.PutAsync(url, null, ct) : await http.DeleteAsync(url, ct);
        return await ReadAsync<LikesDto>(response, ct);
    }

    public async Task<IReadOnlyList<CommentDto>> GetCommentsAsync(FeedKind kind, Guid id, CancellationToken ct = default) =>
        await GetAsync<List<CommentDto>>($"{FeedUrl(kind, id)}/comments", ct);

    public Task<CommentDto> AddCommentAsync(FeedKind kind, Guid id, string text, CancellationToken ct = default) =>
        SendAsync<AddCommentRequest, CommentDto>(HttpMethod.Post, $"{FeedUrl(kind, id)}/comments", new AddCommentRequest(text), ct);

    public Task DeleteCommentAsync(FeedKind kind, Guid id, Guid commentId, CancellationToken ct = default) =>
        DeleteAsync($"{FeedUrl(kind, id)}/comments/{commentId}", ct);

    public async Task<PhotoDto> UploadPhotoAsync(Stream image, CancellationToken ct = default)
    {
        using var content = new StreamContent(image);
        content.Headers.ContentType = new("application/octet-stream"); // a API descobre o formato pelo conteúdo
        using var response = await http.PostAsync("api/posts/photos", content, ct);
        return await ReadAsync<PhotoDto>(response, ct);
    }

    public Task DeletePhotoDraftAsync(Guid id, CancellationToken ct = default) => DeleteAsync($"api/posts/photos/{id}", ct);

    public Task<PostDto> CreatePostAsync(CreatePostRequest request, CancellationToken ct = default) =>
        SendAsync<CreatePostRequest, PostDto>(HttpMethod.Post, "api/posts", request, ct);

    public async Task<PostDto?> GetPostAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"api/posts/{id}", ct);
        return response.StatusCode == System.Net.HttpStatusCode.NotFound ? null : await ReadAsync<PostDto>(response, ct);
    }

    public Task DeletePostAsync(Guid id, CancellationToken ct = default) => DeleteAsync($"api/posts/{id}", ct);

    public async Task SendConfirmationEmailAsync(CancellationToken ct = default)
    {
        using var response = await http.PostAsync("api/me/confirmation-email", null, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task DeleteMeAsync(CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync("api/me", ct);
        await EnsureSuccessAsync(response, ct);
    }

    public Task<AccountDto> RenameMeAsync(string name, CancellationToken ct = default) =>
        SendAsync<RenameAccountRequest, AccountDto>(HttpMethod.Put, "api/me", new RenameAccountRequest(name), ct);

    public async Task ChangePasswordAsync(string current, string replacement, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/me/password", new ChangePasswordRequest(current, replacement), ct);
        await EnsureSuccessAsync(response, ct);
    }

    public Task<TripExpensesDto> GetExpensesAsync(Guid tripId, CancellationToken ct = default) =>
        GetAsync<TripExpensesDto>($"api/trips/{tripId}/expenses", ct);

    public Task<TripExpensesDto> AddExpenseAsync(Guid tripId, SaveExpenseRequest request, CancellationToken ct = default) =>
        SendAsync<SaveExpenseRequest, TripExpensesDto>(HttpMethod.Post, $"api/trips/{tripId}/expenses", request, ct);

    public Task<TripExpensesDto> UpdateExpenseAsync(Guid tripId, Guid expenseId, SaveExpenseRequest request, CancellationToken ct = default) =>
        SendAsync<SaveExpenseRequest, TripExpensesDto>(HttpMethod.Put, $"api/trips/{tripId}/expenses/{expenseId}", request, ct);

    public Task<TripExpensesDto> DeleteExpenseAsync(Guid tripId, Guid expenseId, CancellationToken ct = default) =>
        DeleteAsync<TripExpensesDto>($"api/trips/{tripId}/expenses/{expenseId}", ct);

    public async Task<TripExpensesDto> FillRatesAsync(Guid tripId, CancellationToken ct = default)
    {
        using var response = await http.PostAsync($"api/trips/{tripId}/expenses/fill-rates", null, ct);
        return await ReadAsync<TripExpensesDto>(response, ct);
    }

    public async Task<ExchangeRateDto?> GetExchangeRateAsync(string from, string to, DateOnly? date, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"api/exchange-rates?from={from}&to={to}{(date is { } day ? $"&date={day:yyyy-MM-dd}" : "")}", ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<ExchangeRateDto>(ct) : null;
        }
        catch (HttpRequestException)
        {
            return null; // é só uma sugestão: a taxa pode escrever-se à mão
        }
    }

    public Task<TripExpensesDto> AddPaymentAsync(Guid tripId, SavePaymentRequest request, CancellationToken ct = default) =>
        SendAsync<SavePaymentRequest, TripExpensesDto>(HttpMethod.Post, $"api/trips/{tripId}/payments", request, ct);

    public Task<TripExpensesDto> DeletePaymentAsync(Guid tripId, Guid paymentId, CancellationToken ct = default) =>
        DeleteAsync<TripExpensesDto>($"api/trips/{tripId}/payments/{paymentId}", ct);

    public Task<TripExpensesDto> SetBudgetAsync(Guid tripId, ExpenseCategory category, SaveBudgetRequest request, CancellationToken ct = default) =>
        SendAsync<SaveBudgetRequest, TripExpensesDto>(HttpMethod.Put, $"api/trips/{tripId}/budget/{category}", request, ct);

    // ---------- Auxiliares ----------

    private async Task<T> GetAsync<T>(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<T>(ct)
               ?? throw new ApiException("O servidor devolveu uma resposta vazia.");
    }

    /// <summary>Apaga e devolve o que ficou.</summary>
    private async Task<T> DeleteAsync<T>(string url, CancellationToken ct)
    {
        using var response = await http.DeleteAsync(url, ct);
        return await ReadAsync<T>(response, ct);
    }

    private async Task DeleteAsync(string url, CancellationToken ct)
    {
        using var response = await http.DeleteAsync(url, ct);
        await EnsureSuccessAsync(response, ct);
    }

    private async Task<TResponse> SendAsync<TBody, TResponse>(HttpMethod method, string url, TBody body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        using var response = await http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<TResponse>(ct)
               ?? throw new ApiException("O servidor devolveu uma resposta vazia.");
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<T>(ct)
               ?? throw new ApiException("O servidor devolveu uma resposta vazia.");
    }

    /// <summary>Transforma as respostas de erro (ProblemDetails) numa mensagem para o utilizador.</summary>
    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
            return;

        switch (response.StatusCode)
        {
            case System.Net.HttpStatusCode.Unauthorized:
                throw new ApiException("A tua sessão terminou. Entra outra vez para continuar.");
        }

        var message = $"Não foi possível falar com o servidor (erro {(int)response.StatusCode}).";
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemPayload>(ct);
            if (problem?.Errors is { Count: > 0 } errors)
                message = string.Join(" ", errors.SelectMany(e => e.Value));
            else if (!string.IsNullOrWhiteSpace(problem?.Title))
                message = problem.Title;
        }
        catch
        {
            // A resposta não era JSON: fica a mensagem genérica.
        }

        throw new ApiException(message);
    }

    private sealed class ProblemPayload
    {
        public string? Title { get; set; }
        public Dictionary<string, string[]>? Errors { get; set; }
    }
}
