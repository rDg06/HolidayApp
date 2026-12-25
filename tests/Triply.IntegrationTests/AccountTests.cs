using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>
/// Contas com ASP.NET Core Identity: registo, login (email ou username), sessão, os dados de
/// cada pessoa, alterar, exportar e apagar.
/// </summary>
public sealed class AccountTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private HttpClient Browser() => _factory.Browser();

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email, string name = "Ana",
        string password = AppFactory.Password, string? username = null, string? inviteCode = null) =>
        client.PostAsJsonAsync("api/auth/register", new RegisterRequest(name, email, password, username, inviteCode));

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string login, string password = AppFactory.Password) =>
        client.PostAsJsonAsync("api/auth/login", new LoginRequest(login, password));

    private static Task<HttpResponseMessage> CreateEventAsync(HttpClient client, string title) =>
        client.PostAsJsonAsync("api/events",
            new SaveCalendarEventRequest(title, new DateOnly(2026, 8, 3), new DateOnly(2026, 8, 7), EventType.Vacation, null));

    private static async Task<IReadOnlyList<string>> TitlesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<CalendarEventDto>>("api/events?year=2026"))!.Select(e => e.Title).ToList();

    private static async Task<string> FirstErrorAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<AuthErrorDto>())!.Errors[0];

    [Fact]
    public async Task Without_a_session_the_api_returns_401()
    {
        var client = Browser();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/auth/session")).StatusCode);
    }

    [Fact]
    public async Task Health_check_answers_without_a_session()
    {
        var response = await Browser().GetAsync("health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Register_signs_in_and_the_session_says_who_it_is()
    {
        var client = Browser();

        var response = await RegisterAsync(client, "Ana.Silva@Example.com", name: " Ana Silva ");
        var session = await client.GetFromJsonAsync<SessionDto>("api/auth/session");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("ana.silva", "Ana Silva", "ana.silva@example.com"), (session!.Username, session.Name, session.Email));
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("triply.session=") && c.Contains("httponly", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("ana@example.com", "short", "pelo menos 8")]
    [InlineData("not-an-email", AppFactory.Password, "email válido")]
    public async Task Invalid_data_creates_no_account(string email, string password, string message)
    {
        var response = await RegisterAsync(Browser(), email, password: password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(message, await FirstErrorAsync(response));
        Assert.Equal(0, await _factory.WithDbAsync(db => db.Users.CountAsync()));
    }

    [Fact]
    public async Task No_two_accounts_with_the_same_email_or_username()
    {
        await RegisterAsync(Browser(), "ana@example.com", username: "ana");

        var sameEmail = await RegisterAsync(Browser(), "ANA@example.com", username: "other");
        var sameUsername = await RegisterAsync(Browser(), "other@example.com", username: "@Ana");

        Assert.Contains("Já existe uma conta com este email", await FirstErrorAsync(sameEmail));
        Assert.Contains("já está ocupado", await FirstErrorAsync(sameUsername));
        Assert.Equal(1, await _factory.WithDbAsync(db => db.Users.CountAsync()));
    }

    [Fact]
    public async Task Sign_in_with_email_or_username_and_only_with_the_right_password()
    {
        await RegisterAsync(Browser(), "ana@example.com", username: "ana.silva");
        var client = Browser();

        var wrong = await LoginAsync(client, "ana@example.com", "wrong-password");
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("estão errados", await FirstErrorAsync(wrong));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/settings")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, "@ana.silva")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("api/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(Browser(), " ANA@example.com ")).StatusCode);
    }

    [Fact]
    public async Task An_unknown_account_gets_the_same_answer_as_a_wrong_password()
    {
        var response = await LoginAsync(Browser(), "nobody@example.com");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("estão errados", await FirstErrorAsync(response));
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        await RegisterAsync(Browser(), "ana@example.com");

        for (var i = 0; i < 5; i++)
            await LoginAsync(Browser(), "ana@example.com", "wrong-password");
        var right = await LoginAsync(Browser(), "ana@example.com");

        Assert.Equal(HttpStatusCode.BadRequest, right.StatusCode);
        Assert.Contains("bloqueada", await FirstErrorAsync(right));
    }

    [Fact]
    public async Task Each_account_only_sees_its_own_data()
    {
        var ana = await _factory.SignedInAsync("ana@example.com");
        var rui = await _factory.SignedInAsync("rui@example.com", "Rui");

        await CreateEventAsync(ana, "Férias da Ana");
        await CreateEventAsync(rui, "Férias do Rui");

        Assert.Equal(["Férias da Ana"], await TitlesAsync(ana));
        Assert.Equal(["Férias do Rui"], await TitlesAsync(rui));
    }

    [Fact]
    public async Task Renaming_updates_the_account()
    {
        var client = await _factory.SignedInAsync("ana@example.com", username: "ana");

        var response = await client.PutAsJsonAsync("api/me", new RenameAccountRequest(" Ana Maria "));
        var empty = await client.PutAsJsonAsync("api/me", new RenameAccountRequest(" "));

        Assert.Equal(new AccountDto("Ana Maria", "ana@example.com", "ana"), await response.Content.ReadFromJsonAsync<AccountDto>());
        Assert.Equal("Ana Maria", (await client.GetFromJsonAsync<AccountDto>("api/me"))!.Name);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_asks_for_the_current_one_and_the_new_one_works()
    {
        var client = await _factory.SignedInAsync("ana@example.com");

        var wrong = await client.PostAsJsonAsync("api/me/password", new ChangePasswordRequest("wrong", "new-password-2"));
        var tooShort = await client.PostAsJsonAsync("api/me/password", new ChangePasswordRequest(AppFactory.Password, "short"));
        var ok = await client.PostAsJsonAsync("api/me/password", new ChangePasswordRequest(AppFactory.Password, "new-password-2"));

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("password atual está errada", await wrong.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LoginAsync(Browser(), "ana@example.com")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(Browser(), "ana@example.com", "new-password-2")).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_signs_out_the_other_devices_but_not_this_one()
    {
        var client = await _factory.SignedInAsync("ana@example.com");
        var otherDevice = Browser();
        await LoginAsync(otherDevice, "ana@example.com");
        Assert.Equal(HttpStatusCode.OK, (await otherDevice.GetAsync("api/settings")).StatusCode);

        (await client.PostAsJsonAsync("api/me/password", new ChangePasswordRequest(AppFactory.Password, "new-password-2"))).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("api/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("api/settings")).StatusCode);
    }

    [Fact]
    public async Task Export_has_the_account_data_without_secrets()
    {
        var client = await _factory.SignedInAsync("ana@example.com");
        await CreateEventAsync(client, "Férias da Ana");

        var response = await client.GetAsync("api/me/export");
        var json = await response.Content.ReadAsStringAsync();

        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("triply-dados-", response.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        Assert.Contains("Férias da Ana", json);
        Assert.Contains("ana@example.com", json);
        Assert.DoesNotContain("PasswordHash", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SecurityStamp", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Deleting_the_account_deletes_the_data_and_ends_every_session()
    {
        var client = await _factory.SignedInAsync("ana@example.com");
        await CreateEventAsync(client, "Férias da Ana");
        var otherDevice = Browser();
        await LoginAsync(otherDevice, "ana@example.com");

        var deleted = await client.DeleteAsync("api/me");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("api/me")).StatusCode);
        Assert.Equal(0, await _factory.WithDbAsync(db => db.Events.IgnoreQueryFilters().CountAsync()));
        Assert.Equal(0, await _factory.WithDbAsync(db => db.Users.CountAsync()));
    }

    [Fact]
    public async Task Logout_ends_the_session()
    {
        var client = await _factory.SignedInAsync("ana@example.com");

        var response = await client.PostAsync("api/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/settings")).StatusCode);
    }

    [Fact]
    public async Task Logout_cannot_be_done_with_a_get()
    {
        var client = await _factory.SignedInAsync("ana@example.com");

        await client.GetAsync("api/auth/logout");

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("api/settings")).StatusCode);
    }

    [Fact]
    public async Task Without_a_chosen_username_one_is_made_from_the_email()
    {
        await RegisterAsync(Browser(), "ana.silva+trips@example.com");
        var second = await _factory.SignedInAsync("ana.silva@other.com");

        Assert.Equal("ana.silva2", (await second.GetFromJsonAsync<AccountDto>("api/me"))!.Username);
    }

    [Fact]
    public async Task Username_can_be_changed_but_not_to_one_that_is_taken_or_invalid()
    {
        await _factory.SignedInAsync("rui@example.com", "Rui", username: "rui");
        var ana = await _factory.SignedInAsync("ana@example.com", username: "ana");

        var taken = await ana.PutAsJsonAsync("api/me/username", new ChangeUsernameRequest("Rui"));
        var invalid = await ana.PutAsJsonAsync("api/me/username", new ChangeUsernameRequest("ana silva"));
        var ok = await ana.PutAsJsonAsync("api/me/username", new ChangeUsernameRequest("@Ana.Maria"));

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (taken.StatusCode, invalid.StatusCode));
        Assert.Equal("ana.maria", (await ok.Content.ReadFromJsonAsync<AccountDto>())!.Username);
    }

    [Fact]
    public async Task Requests_with_a_form_body_are_refused_so_other_sites_cannot_post_them()
    {
        var response = await Browser().PostAsync("api/auth/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["login"] = "ana@example.com",
            ["password"] = AppFactory.Password,
        }));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }
}

/// <summary>Código de convite (beta fechada): só quando está configurado.</summary>
public sealed class InviteCodeTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new(settings: new() { ["Auth:InviteCode"] = "beta-2026" });

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task With_an_invite_code_configured_registering_needs_it()
    {
        var client = _factory.Browser();

        var options = await client.GetFromJsonAsync<RegistrationOptionsDto>("api/auth/registration");
        var wrong = await client.PostAsJsonAsync("api/auth/register", new RegisterRequest("Ana", "ana@example.com", AppFactory.Password, null, "wrong"));
        var right = await client.PostAsJsonAsync("api/auth/register", new RegisterRequest("Ana", "ana@example.com", AppFactory.Password, null, "beta-2026"));

        Assert.True(options!.InviteCodeRequired);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
    }
}
