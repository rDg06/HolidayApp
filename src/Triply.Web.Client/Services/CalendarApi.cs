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

    public Task<CalendarEventDto> GetEventAsync(Guid id, CancellationToken ct = default) =>
        GetAsync<CalendarEventDto>($"api/events/{id}", ct);

    public Task<CalendarEventDto> CreateEventAsync(SaveCalendarEventRequest request, CancellationToken ct = default) =>
        SendAsync<SaveCalendarEventRequest, CalendarEventDto>(HttpMethod.Post, "api/events", request, ct);

    public Task<CalendarEventDto> UpdateEventAsync(Guid id, SaveCalendarEventRequest request, CancellationToken ct = default) =>
        SendAsync<SaveCalendarEventRequest, CalendarEventDto>(HttpMethod.Put, $"api/events/{id}", request, ct);

    public async Task DeleteEventAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/events/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task<IReadOnlyList<VacationSummaryDto>> GetVacationsAsync(CancellationToken ct = default) =>
        await GetAsync<List<VacationSummaryDto>>("api/vacations", ct);

    public Task<VacationPlanDto> GetPlanAsync(Guid eventId, CancellationToken ct = default) =>
        GetAsync<VacationPlanDto>($"api/events/{eventId}/plan", ct);

    public Task<VacationPlanDto> SavePlanAsync(Guid eventId, VacationPlanDto plan, CancellationToken ct = default) =>
        SendAsync<VacationPlanDto, VacationPlanDto>(HttpMethod.Put, $"api/events/{eventId}/plan", plan, ct);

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

    public Task<TripSharingDto> GetSharingAsync(Guid eventId, CancellationToken ct = default) =>
        GetAsync<TripSharingDto>($"api/events/{eventId}/sharing", ct);

    public Task<TripSharingDto> SetTripPublicAsync(Guid eventId, bool isPublic, CancellationToken ct = default) =>
        SendAsync<SetTripVisibilityRequest, TripSharingDto>(HttpMethod.Put, $"api/events/{eventId}/sharing", new SetTripVisibilityRequest(isPublic), ct);

    public Task<TripSharingDto> AddTripMemberAsync(Guid eventId, string person, bool canEdit, CancellationToken ct = default) =>
        SendAsync<AddTripMemberRequest, TripSharingDto>(HttpMethod.Post, $"api/events/{eventId}/sharing/members", new AddTripMemberRequest(person, canEdit), ct);

    public Task<TripSharingDto> SetTripMemberAsync(Guid eventId, string username, bool canEdit, CancellationToken ct = default) =>
        SendAsync<SetTripMemberRequest, TripSharingDto>(HttpMethod.Put,
            $"api/events/{eventId}/sharing/members/{Uri.EscapeDataString(username)}", new SetTripMemberRequest(canEdit), ct);

    public async Task RemoveTripMemberAsync(Guid eventId, string username, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/events/{eventId}/sharing/members/{Uri.EscapeDataString(username)}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    public Task<FeedPageDto> GetFeedAsync(int skip, string? username = null, CancellationToken ct = default) =>
        GetAsync<FeedPageDto>($"api/feed?skip={skip}" + (username is null ? "" : $"&user={Uri.EscapeDataString(username)}"), ct);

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

    public async Task<TripLikesDto> SetLikeAsync(Guid eventId, bool like, CancellationToken ct = default)
    {
        using var response = like
            ? await http.PutAsync($"api/events/{eventId}/like", null, ct)
            : await http.DeleteAsync($"api/events/{eventId}/like", ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<TripLikesDto>(ct)
               ?? throw new ApiException("O servidor devolveu uma resposta vazia.");
    }

    public async Task<IReadOnlyList<TripCommentDto>> GetCommentsAsync(Guid eventId, CancellationToken ct = default) =>
        await GetAsync<List<TripCommentDto>>($"api/events/{eventId}/comments", ct);

    public Task<TripCommentDto> AddCommentAsync(Guid eventId, string text, CancellationToken ct = default) =>
        SendAsync<AddTripCommentRequest, TripCommentDto>(HttpMethod.Post, $"api/events/{eventId}/comments", new AddTripCommentRequest(text), ct);

    public async Task DeleteCommentAsync(Guid eventId, Guid commentId, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/events/{eventId}/comments/{commentId}", ct);
        await EnsureSuccessAsync(response, ct);
    }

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

    // ---------- Helpers ----------

    private async Task<T> GetAsync<T>(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<T>(ct)
               ?? throw new ApiException("O servidor devolveu uma resposta vazia.");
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
