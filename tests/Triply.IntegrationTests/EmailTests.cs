using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>Confirmação de email e recuperação de password, com os links que chegam por email.</summary>
public sealed class EmailTests : IAsyncLifetime
{
    private const string Ana = "ana@example.com";
    private const string NewPassword = "new-password-2";
    private readonly AppFactory _factory = new(settings: new() { ["Auth:AttemptsPerMinute"] = "100" });

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<HttpClient> UnconfirmedAsync(string email = Ana, string? username = "ana") =>
        _factory.SignedInAsync(email, username: username, confirmed: false);

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string password) =>
        client.PostAsJsonAsync("api/auth/login", new LoginRequest(Ana, password));

    private async Task<(Guid User, string Token)> ResetLinkAsync()
    {
        (await _factory.Browser().PostAsJsonAsync("api/auth/forgot-password", new ForgotPasswordRequest(Ana))).EnsureSuccessStatusCode();
        return FakeMailbox.Link(await _factory.Mailbox.WaitForAsync(Ana, "password nova"));
    }

    private Task<HttpResponseMessage> ResetAsync(Guid user, string token, string password = NewPassword) =>
        _factory.Browser().PostAsJsonAsync("api/auth/reset-password", new ResetPasswordRequest(user, token, password));

    private static async Task<Guid> TripAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("api/events",
            new SaveCalendarEventRequest("Roma", new DateOnly(2026, 8, 3), new DateOnly(2026, 8, 7), EventType.Vacation, null));
        return (await response.Content.ReadFromJsonAsync<CalendarEventDto>())!.Id;
    }

    [Fact]
    public async Task Registering_sends_a_link_that_confirms_the_email()
    {
        var client = await UnconfirmedAsync();
        Assert.False((await client.GetFromJsonAsync<AccountDto>("api/me"))!.EmailConfirmed);

        var message = await _factory.Mailbox.WaitForAsync(Ana, "Confirma");
        var (user, token) = FakeMailbox.Link(message);
        var response = await _factory.Browser().PostAsJsonAsync("api/auth/confirm-email", new ConfirmEmailRequest(user, token));

        Assert.StartsWith("http://localhost:5180/confirm-email?", message.Text[message.Text.IndexOf("http", StringComparison.Ordinal)..]);
        Assert.DoesNotContain(Ana, message.Text);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True((await client.GetFromJsonAsync<AccountDto>("api/me"))!.EmailConfirmed);
    }

    [Fact]
    public async Task Unconfirmed_accounts_can_plan_but_not_publish_or_comment()
    {
        var ana = await UnconfirmedAsync();
        var rui = await _factory.SignedInAsync("rui@example.com", "Rui", "rui");
        var mine = await TripAsync(ana);
        var his = await TripAsync(rui);
        (await rui.PutAsJsonAsync($"api/trips/{his}/sharing", new SetTripVisibilityRequest(true))).EnsureSuccessStatusCode();

        var publish = await ana.PutAsJsonAsync($"api/trips/{mine}/sharing", new SetTripVisibilityRequest(true));
        var comment = await ana.PostAsJsonAsync($"api/trips/{his}/comments", new AddCommentRequest("Olá"));
        var plan = await ana.PutAsJsonAsync($"api/trips/{mine}/plan", new VacationPlanDto { Tasks = [new PlanTaskDto { Text = "Roma" }] });

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (publish.StatusCode, comment.StatusCode));
        Assert.Contains("Confirma primeiro", await publish.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, plan.StatusCode);
    }

    [Fact]
    public async Task Someone_who_registered_with_another_persons_email_does_not_get_their_trips()
    {
        await UnconfirmedAsync("friend@example.com", "impostor");
        var rui = await _factory.SignedInAsync("rui@example.com", "Rui", "rui");
        var trip = await TripAsync(rui);

        var response = await rui.PostAsJsonAsync($"api/trips/{trip}/sharing/members", new AddTripMemberRequest("friend@example.com", false));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await _factory.WithDbAsync(db => db.TripMembers.CountAsync()));
    }

    [Fact]
    public async Task Another_confirmation_link_can_be_asked_for_once_a_minute()
    {
        var client = await UnconfirmedAsync();

        var tooSoon = await client.PostAsync("api/me/confirmation-email", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, tooSoon.StatusCode);
    }

    [Fact]
    public async Task The_reset_link_sets_a_new_password_ends_the_sessions_and_works_once()
    {
        var oldSession = await UnconfirmedAsync();
        for (var i = 0; i < 5; i++)
            await LoginAsync(_factory.Browser(), "wrong-password"); // conta bloqueada
        var (user, token) = await ResetLinkAsync();

        var first = await ResetAsync(user, token);
        var second = await ResetAsync(user, token, "another-password-3");

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Contains("já foi usado", (await second.Content.ReadFromJsonAsync<AuthErrorDto>())!.Errors[0]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.GetAsync("api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LoginAsync(_factory.Browser(), AppFactory.Password)).StatusCode);

        var client = _factory.Browser();
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, NewPassword)).StatusCode);
        Assert.True((await client.GetFromJsonAsync<AccountDto>("api/me"))!.EmailConfirmed);
        await _factory.Mailbox.WaitForAsync(Ana, "foi alterada");
    }

    [Fact]
    public async Task A_changed_link_or_one_of_another_account_or_kind_is_refused()
    {
        await UnconfirmedAsync();
        await UnconfirmedAsync("rui@example.com", "rui");
        var (user, token) = await ResetLinkAsync();
        var (rui, _) = FakeMailbox.Link(await _factory.Mailbox.WaitForAsync("rui@example.com", "Confirma"));
        var (_, confirmToken) = FakeMailbox.Link(await _factory.Mailbox.WaitForAsync(Ana, "Confirma"));

        foreach (var response in new[]
                 {
                     await ResetAsync(user, token[..^4]), await ResetAsync(user, "%%%"), await ResetAsync(user, ""),
                     await ResetAsync(rui, token), await ResetAsync(user, confirmToken), await ResetAsync(Guid.Empty, token),
                 })
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(_factory.Browser(), AppFactory.Password)).StatusCode);
    }

    [Fact]
    public async Task Asking_for_a_reset_does_not_reveal_which_emails_have_an_account()
    {
        await UnconfirmedAsync();

        var known = await _factory.Browser().PostAsJsonAsync("api/auth/forgot-password", new ForgotPasswordRequest(Ana));
        var unknown = await _factory.Browser().PostAsJsonAsync("api/auth/forgot-password", new ForgotPasswordRequest("nobody@example.com"));

        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (known.StatusCode, unknown.StatusCode));
        await _factory.Mailbox.WaitForAsync(Ana, "password nova");
        Assert.DoesNotContain(_factory.Mailbox.Sent, m => m.To == "nobody@example.com");
    }

    [Fact]
    public async Task A_failed_send_is_tried_again()
    {
        _factory.Mailbox.Failures = 1;

        await UnconfirmedAsync();

        await _factory.Mailbox.WaitForAsync(Ana, "Confirma");
    }

    [Fact]
    public async Task Names_with_html_are_encoded_in_the_email()
    {
        await _factory.SignedInAsync(Ana, "<img src=x>", "ana", confirmed: false);

        var message = await _factory.Mailbox.WaitForAsync(Ana, "Confirma");

        Assert.DoesNotContain("<img", message.Html);
    }

    [Fact]
    public async Task Changing_the_username_keeps_the_session()
    {
        var client = await _factory.SignedInAsync(Ana, username: "ana");

        (await client.PutAsJsonAsync("api/me/username", new ChangeUsernameRequest("ana.maria"))).EnsureSuccessStatusCode();

        Assert.Equal("ana.maria", (await client.GetFromJsonAsync<AccountDto>("api/me"))!.Username);
    }
}

/// <summary>Um servidor sem envio de emails: não se exige o que ninguém consegue fazer.</summary>
public sealed class NoEmailTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new(settings: new() { ["Email:Host"] = "" });

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Without_email_publishing_needs_no_confirmation_and_recovery_says_it_is_off()
    {
        var client = await _factory.SignedInAsync(confirmed: false);
        var created = await client.PostAsJsonAsync("api/events",
            new SaveCalendarEventRequest("Roma", new DateOnly(2026, 8, 3), new DateOnly(2026, 8, 7), EventType.Vacation, null));
        var trip = (await created.Content.ReadFromJsonAsync<CalendarEventDto>())!.Id;

        var publish = await client.PutAsJsonAsync($"api/trips/{trip}/sharing", new SetTripVisibilityRequest(true));
        var forgot = await client.PostAsJsonAsync("api/auth/forgot-password", new ForgotPasswordRequest("ana@example.com"));

        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, forgot.StatusCode);
        Assert.Empty(_factory.Mailbox.Sent);
    }
}
