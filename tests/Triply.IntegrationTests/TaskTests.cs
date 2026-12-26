using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>As tarefas da viagem: prazo, responsável e a passagem do JSON para a tabela.</summary>
public sealed class TaskTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();
    private HttpClient _ana = default!;
    private Guid _trip;

    public async Task InitializeAsync()
    {
        _ana = await _factory.SignedInAsync("ana@example.com", "Ana", "ana");
        _trip = (await (await _ana.PostAsJsonAsync("api/trips", new SaveTripRequest("Roma", May(3), May(7)))).Content.ReadFromJsonAsync<TripDto>())!.Id;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static DateOnly May(int day) => new(2027, 5, day);
    private Task<HttpResponseMessage> SaveAsync(params PlanTaskDto[] tasks) =>
        _ana.PutAsJsonAsync($"api/trips/{_trip}/plan", new VacationPlanDto { Tasks = [.. tasks], RouteMode = RouteMode.Bike });
    private async Task<List<PlanTaskDto>> LoadAsync(HttpClient? client = null) =>
        (await (client ?? _ana).GetFromJsonAsync<VacationPlanDto>($"api/trips/{_trip}/plan"))!.Tasks;

    private async Task<HttpClient> MemberAsync(string name)
    {
        var client = await _factory.SignedInAsync($"{name}@example.com", name, name);
        (await _ana.PostAsJsonAsync($"api/trips/{_trip}/sharing/members", new AddTripMemberRequest(name, true))).EnsureSuccessStatusCode();
        return client;
    }

    [Fact]
    public async Task Keeps_id_order_due_date_and_person()
    {
        await MemberAsync("rui");
        (await SaveAsync(new() { Text = " Passaporte ", DueDate = new(2027, 1, 15), AssignedTo = "rui" }, new() { Text = "Malas", Done = true })).EnsureSuccessStatusCode();
        var tasks = await LoadAsync();
        Assert.Equal(("Passaporte", new DateOnly(2027, 1, 15), "rui", false), (tasks[0].Text, tasks[0].DueDate, tasks[0].AssignedTo, tasks[0].Done));

        (await SaveAsync(tasks[1], tasks[0])).EnsureSuccessStatusCode();
        Assert.Equal([tasks[1].Id, tasks[0].Id], (await LoadAsync()).Select(t => t.Id));
        Assert.Contains("Passaporte", await _ana.GetStringAsync("api/me/export"));

        (await SaveAsync(tasks[1])).EnsureSuccessStatusCode();
        Assert.Equal(1, await _factory.WithDbAsync(db => db.TripTasks.CountAsync()));
        Assert.Equal(HttpStatusCode.BadRequest, (await SaveAsync(new PlanTaskDto { Text = "x", DueDate = new(1, 1, 1) })).StatusCode);
    }

    [Fact]
    public async Task Whoever_leaves_or_deletes_the_account_leaves_the_tasks_free()
    {
        await MemberAsync("rui");
        var eva = await MemberAsync("eva");
        await _factory.SignedInAsync("zoe@example.com", "Zoe", "zoe");
        (await SaveAsync(new() { Text = "a", AssignedTo = "rui" }, new() { Text = "b", AssignedTo = "eva" }, new() { Text = "c", AssignedTo = "zoe" })).EnsureSuccessStatusCode();
        Assert.Equal(["rui", "eva", null], (await LoadAsync()).Select(t => t.AssignedTo)); // a Zoe não está na viagem

        var open = await LoadAsync();
        (await _ana.DeleteAsync($"api/trips/{_trip}/sharing/members/rui")).EnsureSuccessStatusCode();
        (await eva.DeleteAsync("api/me")).EnsureSuccessStatusCode();
        Assert.All(await LoadAsync(), t => Assert.Null(t.AssignedTo));

        // Quem tinha o plano aberto ainda o consegue guardar
        (await SaveAsync([.. open])).EnsureSuccessStatusCode();
        Assert.All(await LoadAsync(), t => Assert.Null(t.AssignedTo));
    }

    [Fact]
    public async Task Strangers_do_not_see_who_does_what()
    {
        (await SaveAsync(new PlanTaskDto { Text = "Malas", AssignedTo = "ana" })).EnsureSuccessStatusCode();
        (await _ana.PutAsJsonAsync($"api/trips/{_trip}/sharing", new SetTripVisibilityRequest(true))).EnsureSuccessStatusCode();
        var eva = await _factory.SignedInAsync("eva@example.com", "Eva", "eva");
        Assert.Null((await LoadAsync(eva)).Single().AssignedTo);
    }

    [Fact]
    public async Task A_trip_with_money_does_not_turn_into_another_kind_of_entry()
    {
        (await _ana.PostAsJsonAsync($"api/trips/{_trip}/expenses", new SaveExpenseRequest(ExpenseCategory.Food, null, 5, "EUR"))).EnsureSuccessStatusCode();
        var change = new SaveCalendarEventRequest("Roma", May(3), May(7), EventType.Other, null);
        Assert.Equal(HttpStatusCode.BadRequest, (await _ana.PutAsJsonAsync($"api/events/{_trip}", change)).StatusCode);
        Assert.Equal(1, await _factory.WithDbAsync(db => db.TripExpenses.CountAsync()));
    }

    [Fact]
    public async Task Old_tasks_move_to_the_table_and_can_go_back()
    {
        var empty = (await (await _ana.PostAsJsonAsync("api/trips", new SaveTripRequest("Oslo", May(3), May(7)))).Content.ReadFromJsonAsync<TripDto>())!.Id;
        await MigrateAsync("ContasDoGrupo");
        await InsertAsync(_trip, """{"routeMode":"Car","tasks":[{"text":"Malas","done":true},{"text":" "},{"text":"Seguro","done":false}]}""");
        await InsertAsync(empty, """{"tasks":null}""");

        async Task CheckAsync()
        {
            var plan = (await _ana.GetFromJsonAsync<VacationPlanDto>($"api/trips/{_trip}/plan"))!;
            Assert.Equal(RouteMode.Car, plan.RouteMode);
            Assert.Equal([("Malas", true), ("Seguro", false)], plan.Tasks.Select(t => (t.Text, t.Done)));
            var other = (await _ana.GetFromJsonAsync<VacationPlanDto>($"api/trips/{empty}/plan"))!;
            Assert.Equal((RouteMode.Walk, 0), (other.RouteMode, other.Tasks.Count));
        }

        await MigrateAsync(null);
        await CheckAsync();
        await MigrateAsync("ContasDoGrupo");
        await MigrateAsync(null);
        await CheckAsync();
    }

    private Task<int> InsertAsync(Guid trip, string content) => _factory.WithDbAsync(db => db.Database.ExecuteSqlAsync($"""
        INSERT INTO "VacationPlans" ("TripId", "UserId", "Content", "UpdatedAtUtc")
        SELECT "Id", "UserId", {content}::jsonb, now() FROM "Trips" WHERE "Id" = {trip}
        """));

    private Task<bool> MigrateAsync(string? target) => _factory.WithDbAsync(async db =>
    {
        await db.GetService<IMigrator>().MigrateAsync(target);
        return true;
    });
}
