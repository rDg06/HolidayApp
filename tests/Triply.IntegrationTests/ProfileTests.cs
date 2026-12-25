using System.Net;
using System.Net.Http.Json;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>Perfis públicos e mudança de email.</summary>
public sealed class ProfileTests : IAsyncLifetime
{
    private const string Old = "ana@example.com";
    private const string New = "ana.nova@example.com";
    private readonly AppFactory _factory = new(settings: new() { ["Auth:AttemptsPerMinute"] = "100" });

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static async Task TripAsync(HttpClient client, string title, bool isPublic)
    {
        var response = await client.PostAsJsonAsync("api/events",
            new SaveCalendarEventRequest(title, new DateOnly(2026, 8, 3), new DateOnly(2026, 8, 7), EventType.Vacation, null));
        var id = (await response.Content.ReadFromJsonAsync<CalendarEventDto>())!.Id;
        if (isPublic)
            (await client.PutAsJsonAsync($"api/events/{id}/sharing", new SetTripVisibilityRequest(true))).EnsureSuccessStatusCode();
    }

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, string email, string password = AppFactory.Password) =>
        client.PostAsJsonAsync("api/me/email", new ChangeEmailRequest(email, password));

    private Task<HttpResponseMessage> ConfirmAsync(Guid user, string token) =>
        _factory.Browser().PostAsJsonAsync("api/auth/confirm-email-change", new ConfirmEmailRequest(user, token));

    private async Task<HttpStatusCode> LoginAsync(string login) =>
        (await _factory.Browser().PostAsJsonAsync("api/auth/login", new LoginRequest(login, AppFactory.Password))).StatusCode;

    [Fact]
    public async Task A_profile_shows_what_is_public_and_never_the_email()
    {
        var ana = await _factory.SignedInAsync(Old, username: "ana");
        var rui = await _factory.SignedInAsync("rui@example.com", "Rui", "rui");
        await TripAsync(ana, "Pública", isPublic: true);
        await TripAsync(ana, "Secreta", isPublic: false);
        await TripAsync(rui, "Do Rui", isPublic: true);
        (await ana.PutAsJsonAsync("api/me/profile", new UpdateProfileRequest(" Ilhas ", "PT"))).EnsureSuccessStatusCode();

        var response = await rui.GetAsync("api/profiles/ANA");
        var profile = (await response.Content.ReadFromJsonAsync<ProfileDto>())!;
        var trips = (await rui.GetFromJsonAsync<FeedPageDto>("api/feed?user=ana"))!.Trips;

        Assert.Equal(("ana", "Ilhas", "PT", 1, false), (profile.Username, profile.Bio, profile.CountryCode, profile.PublicTrips, profile.IsMe));
        Assert.DoesNotContain(Old, await response.Content.ReadAsStringAsync());
        Assert.Equal(["Pública"], trips.Select(t => t.Title));
        Assert.True((await ana.GetFromJsonAsync<ProfileDto>("api/profiles/ana"))!.IsMe);
        Assert.Equal(HttpStatusCode.NotFound, (await rui.GetAsync("api/profiles/nobody")).StatusCode);
        Assert.Empty((await rui.GetFromJsonAsync<FeedPageDto>("api/feed?user=nobody"))!.Trips);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.Browser().GetAsync("api/profiles/ana")).StatusCode);
    }

    [Fact]
    public async Task Invalid_profile_data_is_refused_and_empty_clears_it()
    {
        var ana = await _factory.SignedInAsync(Old);
        await ana.PutAsJsonAsync("api/me/profile", new UpdateProfileRequest("Olá", "PT"));

        Assert.Equal(HttpStatusCode.BadRequest, (await ana.PutAsJsonAsync("api/me/profile", new UpdateProfileRequest(null, "XX"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ana.PutAsJsonAsync("api/me/profile", new UpdateProfileRequest(new string('a', 301), null))).StatusCode);
        var cleared = await (await ana.PutAsJsonAsync("api/me/profile", new UpdateProfileRequest(" ", ""))).Content.ReadFromJsonAsync<AccountDto>();

        Assert.Equal((null, null), (cleared!.Bio, cleared.CountryCode));
    }

    [Fact]
    public async Task The_email_only_changes_after_opening_the_link_sent_to_the_new_one()
    {
        var ana = await _factory.SignedInAsync(Old);

        Assert.Equal(HttpStatusCode.NoContent, (await ChangeAsync(ana, New)).StatusCode);
        var message = await _factory.Mailbox.WaitForAsync(New, "email novo");
        await _factory.Mailbox.WaitForAsync(Old, "Pedido para mudar");
        Assert.Equal(HttpStatusCode.OK, await LoginAsync(Old)); // ainda é o antigo

        var (user, token) = FakeMailbox.Link(message);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(user, token)).StatusCode);

        Assert.DoesNotContain(New, message.Text);
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.BadRequest), (await LoginAsync(New), await LoginAsync(Old)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await ana.GetAsync("api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(user, token)).StatusCode); // só funciona uma vez
    }

    [Fact]
    public async Task Changing_the_password_cancels_the_request()
    {
        var ana = await _factory.SignedInAsync(Old);
        await ChangeAsync(ana, New);
        var (user, token) = FakeMailbox.Link(await _factory.Mailbox.WaitForAsync(New, "email novo"));

        (await ana.PostAsJsonAsync("api/me/password", new ChangePasswordRequest(AppFactory.Password, "new-password-2"))).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(user, token)).StatusCode);
    }

    [Fact]
    public async Task The_request_needs_the_password_and_a_free_valid_email()
    {
        var ana = await _factory.SignedInAsync(Old);
        await _factory.SignedInAsync("rui@example.com", "Rui");

        foreach (var response in new[]
                 {
                     await ChangeAsync(ana, New, "wrong-password"), await ChangeAsync(ana, "not-an-email"),
                     await ChangeAsync(ana, "RUI@example.com"), await ChangeAsync(ana, Old),
                 })
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Someone_else_can_take_the_new_email_first_and_a_broken_link_does_nothing()
    {
        var ana = await _factory.SignedInAsync(Old);
        await ChangeAsync(ana, New);
        var (user, token) = FakeMailbox.Link(await _factory.Mailbox.WaitForAsync(New, "email novo"));
        await _factory.SignedInAsync(New, "Outra");

        var taken = await ConfirmAsync(user, token);
        var broken = await ConfirmAsync(user, token[..^6]);

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (taken.StatusCode, broken.StatusCode));
        Assert.Equal(Old, (await ana.GetFromJsonAsync<AccountDto>("api/me"))!.Email);
    }

    [Fact]
    public async Task An_unconfirmed_address_is_not_told_about_the_change()
    {
        var ana = await _factory.SignedInAsync(Old, confirmed: false);
        await ChangeAsync(ana, New);
        await _factory.Mailbox.WaitForAsync(New, "email novo");
        await Task.Delay(300);

        Assert.DoesNotContain(_factory.Mailbox.Sent, m => m.Subject.Contains("Pedido para mudar"));
    }
}
