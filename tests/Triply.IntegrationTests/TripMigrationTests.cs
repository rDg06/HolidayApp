using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>
/// A migration "Viagens" passa as férias de Events para Trips. Aqui a base de dados volta ao formato
/// antigo, recebe viagens com tudo o que podiam ter, e é atualizada outra vez.
/// </summary>
public sealed class TripMigrationTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<bool> MigrateAsync(string? target) => _factory.WithDbAsync(async db =>
    {
        await db.GetService<IMigrator>().MigrateAsync(target);
        return true;
    });

    private Task<int> SqlAsync(string sql) => _factory.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(sql));

    [Fact]
    public async Task Old_vacations_become_trips_with_everything_they_had_and_can_go_back()
    {
        var ana = await _factory.SignedInAsync("ana@example.com", "Ana", "ana");
        var rui = await _factory.SignedInAsync("rui@example.com", "Rui", "rui");
        await MigrateAsync("Guardados");

        Guid rome = Guid.NewGuid(), empty = Guid.NewGuid(), dentist = Guid.NewGuid(), former = Guid.NewGuid(), post = Guid.NewGuid();
        const string anaId = """(SELECT "Id" FROM "AspNetUsers" WHERE "UserName" = 'ana')""";
        const string ruiId = """(SELECT "Id" FROM "AspNetUsers" WHERE "UserName" = 'rui')""";
        // As chavetas do JSON vão a dobrar, porque o EF Core lê o texto como um formato
        await SqlAsync($$$$"""
            INSERT INTO "Events" ("Id", "UserId", "Title", "StartDate", "EndDate", "Type", "Notes", "IsPublic", "PublishedAtUtc", "CreatedAtUtc") VALUES
              ('{{{{rome}}}}',    {{{{anaId}}}}, 'Roma',     '2027-05-03', '2027-05-07', 'Vacation', 'nota', true,  '2026-10-02T10:00:00Z', '2026-10-01T10:00:00Z'),
              ('{{{{empty}}}}',   {{{{anaId}}}}, 'Sem plano','2027-07-01', '2027-07-02', 'Vacation', null,   false, null, '2026-10-01T10:00:00Z'),
              ('{{{{dentist}}}}', {{{{anaId}}}}, 'Dentista', '2027-06-01', '2027-06-01', 'Personal', null,   false, null, '2026-10-01T10:00:00Z'),
              ('{{{{former}}}}',  {{{{anaId}}}}, 'Já foram', '2027-06-02', '2027-06-03', 'Other',    null,   false, null, '2026-10-01T10:00:00Z');
            INSERT INTO "VacationPlans" ("EventId", "UserId", "Content", "UpdatedAtUtc") VALUES
              ('{{{{rome}}}}',   {{{{anaId}}}}, '{{"destination": " Roma ", "tasks": [{{"text": "Malas", "done": true}}]}}', '2026-10-03T10:00:00Z'),
              ('{{{{former}}}}', {{{{anaId}}}}, '{{"destination": "Faro"}}', '2026-10-03T10:00:00Z');
            INSERT INTO "TripMembers" ("EventId", "UserId", "CanEdit", "AddedAtUtc") VALUES ('{{{{rome}}}}', {{{{ruiId}}}}, true, now());
            INSERT INTO "TripLikes" ("EventId", "UserId", "CreatedAtUtc") VALUES ('{{{{rome}}}}', {{{{ruiId}}}}, now()), ('{{{{former}}}}', {{{{anaId}}}}, now());
            INSERT INTO "TripComments" ("Id", "EventId", "UserId", "Text", "CreatedAtUtc") VALUES (gen_random_uuid(), '{{{{rome}}}}', {{{{ruiId}}}}, 'Que bom!', now());
            INSERT INTO "SavedTrips" ("EventId", "UserId", "CreatedAtUtc") VALUES ('{{{{rome}}}}', {{{{ruiId}}}}, now());
            INSERT INTO "Posts" ("Id", "UserId", "Caption", "EventId", "CreatedAtUtc") VALUES ('{{{{post}}}}', {{{{anaId}}}}, 'Coliseu', '{{{{rome}}}}', now());
            """);

        async Task CheckAsync()
        {
            var trip = (await rui.GetFromJsonAsync<TripDto>($"api/trips/{rome}"))!;
            Assert.Equal(("Roma", "Roma", "EUR", "nota", TripRole.Editor), (trip.Title, trip.Destination, trip.Currency, trip.Notes, trip.Role));
            Assert.Equal((new DateOnly(2027, 5, 3), new DateOnly(2027, 5, 7)), (trip.StartDate, trip.EndDate));
            Assert.Equal("Malas", (await rui.GetFromJsonAsync<VacationPlanDto>($"api/trips/{rome}/plan"))!.Tasks.Single().Text);

            var feed = (await rui.GetFromJsonAsync<FeedPageDto>("api/feed"))!;
            var shown = Assert.Single(feed.Trips);
            Assert.Equal((1, true, 1, true), (shown.Likes, shown.LikedByMe, shown.CommentCount, shown.SavedByMe));
            Assert.Equal(new DateTime(2026, 10, 2, 10, 0, 0, DateTimeKind.Utc), shown.PublishedAtUtc);
            Assert.Equal(rome, feed.Items.Single(i => i.Post is not null).Post!.Trip!.Id);

            var calendar = (await ana.GetFromJsonAsync<List<CalendarEventDto>>("api/events?year=2027"))!;
            Assert.Equal([("Roma", EventType.Vacation), ("Dentista", EventType.Personal), ("Já foram", EventType.Other), ("Sem plano", EventType.Vacation)],
                calendar.Select(e => (e.Title, e.Type)));
            Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"api/trips/{former}")).StatusCode);
            Assert.Equal(1, await _factory.WithDbAsync(db => db.VacationPlans.IgnoreQueryFilters().CountAsync()));
        }

        await MigrateAsync(null);
        await CheckAsync();

        // Voltar atrás e atualizar de novo também não perde nada do que já existia
        await MigrateAsync("Guardados");
        await MigrateAsync(null);
        await CheckAsync();
    }
}
