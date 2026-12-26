using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Triply.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Viagens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Posts_Events_EventId",
                table: "Posts");

            migrationBuilder.DropForeignKey(
                name: "FK_SavedTrips_Events_EventId",
                table: "SavedTrips");

            migrationBuilder.DropForeignKey(
                name: "FK_TripComments_Events_EventId",
                table: "TripComments");

            migrationBuilder.DropForeignKey(
                name: "FK_TripLikes_Events_EventId",
                table: "TripLikes");

            migrationBuilder.DropForeignKey(
                name: "FK_TripMembers_Events_EventId",
                table: "TripMembers");

            migrationBuilder.DropForeignKey(
                name: "FK_VacationPlans_Events_EventId",
                table: "VacationPlans");

            migrationBuilder.CreateTable(
                name: "Trips",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Destination = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    CountryCode = table.Column<string>(type: "character(2)", fixedLength: true, maxLength: 2, nullable: true),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsPublic = table.Column<bool>(type: "boolean", nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Trips", x => x.Id);
                    table.CheckConstraint("CK_Trips_Dates", "\"EndDate\" >= \"StartDate\"");
                    table.ForeignKey(
                        name: "FK_Trips_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Cópia dos dados (escrita à mão: o EF Core não sabe mover linhas entre tabelas). As chaves
            // estrangeiras já foram retiradas, por isso apagar as férias de Events não apaga o que é da viagem.
            // Cada viagem mantém o Id: os links, os gostos, os comentários e as pessoas continuam certos.
            migrationBuilder.Sql("""
                INSERT INTO "Trips" ("Id", "UserId", "Title", "StartDate", "EndDate", "Destination", "Currency",
                                     "Notes", "IsPublic", "PublishedAtUtc", "CreatedAtUtc", "UpdatedAtUtc")
                SELECT e."Id", e."UserId", e."Title", e."StartDate", e."EndDate",
                       left(NULLIF(btrim(p."Content"->>'destination'), ''), 120), 'EUR',
                       e."Notes", e."IsPublic", e."PublishedAtUtc", e."CreatedAtUtc", e."UpdatedAtUtc"
                FROM "Events" e
                LEFT JOIN "VacationPlans" p ON p."EventId" = e."Id"
                WHERE e."Type" = 'Vacation';

                DELETE FROM "Events" WHERE "Type" = 'Vacation';

                -- O destino passou para a viagem
                UPDATE "VacationPlans" SET "Content" = "Content" - 'destination' WHERE "Content" ? 'destination';

                -- Restos de férias que foram mudadas para outro tipo de entrada: já não eram uma viagem
                DELETE FROM "VacationPlans" x WHERE NOT EXISTS (SELECT 1 FROM "Trips" t WHERE t."Id" = x."EventId");
                DELETE FROM "TripMembers"   x WHERE NOT EXISTS (SELECT 1 FROM "Trips" t WHERE t."Id" = x."EventId");
                DELETE FROM "TripLikes"     x WHERE NOT EXISTS (SELECT 1 FROM "Trips" t WHERE t."Id" = x."EventId");
                DELETE FROM "TripComments"  x WHERE NOT EXISTS (SELECT 1 FROM "Trips" t WHERE t."Id" = x."EventId");
                DELETE FROM "SavedTrips"    x WHERE NOT EXISTS (SELECT 1 FROM "Trips" t WHERE t."Id" = x."EventId");
                UPDATE "Posts" x SET "EventId" = NULL
                WHERE x."EventId" IS NOT NULL AND NOT EXISTS (SELECT 1 FROM "Trips" t WHERE t."Id" = x."EventId");
                """);

            migrationBuilder.DropIndex(
                name: "IX_Events_IsPublic_PublishedAtUtc",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "IsPublic",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "PublishedAtUtc",
                table: "Events");

            migrationBuilder.RenameColumn(
                name: "EventId",
                table: "VacationPlans",
                newName: "TripId");

            migrationBuilder.RenameColumn(
                name: "EventId",
                table: "TripMembers",
                newName: "TripId");

            migrationBuilder.RenameColumn(
                name: "EventId",
                table: "TripLikes",
                newName: "TripId");

            migrationBuilder.RenameColumn(
                name: "EventId",
                table: "TripComments",
                newName: "TripId");

            migrationBuilder.RenameIndex(
                name: "IX_TripComments_EventId_CreatedAtUtc",
                table: "TripComments",
                newName: "IX_TripComments_TripId_CreatedAtUtc");

            migrationBuilder.RenameColumn(
                name: "EventId",
                table: "SavedTrips",
                newName: "TripId");

            migrationBuilder.RenameIndex(
                name: "IX_SavedTrips_EventId",
                table: "SavedTrips",
                newName: "IX_SavedTrips_TripId");

            migrationBuilder.RenameColumn(
                name: "EventId",
                table: "Posts",
                newName: "TripId");

            migrationBuilder.RenameIndex(
                name: "IX_Posts_EventId",
                table: "Posts",
                newName: "IX_Posts_TripId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Events_NotATrip",
                table: "Events",
                sql: "\"Type\" <> 'Vacation'");

            migrationBuilder.CreateIndex(
                name: "IX_Trips_IsPublic_PublishedAtUtc",
                table: "Trips",
                columns: new[] { "IsPublic", "PublishedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Trips_UserId_StartDate_EndDate",
                table: "Trips",
                columns: new[] { "UserId", "StartDate", "EndDate" });

            migrationBuilder.AddForeignKey(
                name: "FK_Posts_Trips_TripId",
                table: "Posts",
                column: "TripId",
                principalTable: "Trips",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_SavedTrips_Trips_TripId",
                table: "SavedTrips",
                column: "TripId",
                principalTable: "Trips",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_TripComments_Trips_TripId",
                table: "TripComments",
                column: "TripId",
                principalTable: "Trips",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_TripLikes_Trips_TripId",
                table: "TripLikes",
                column: "TripId",
                principalTable: "Trips",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_TripMembers_Trips_TripId",
                table: "TripMembers",
                column: "TripId",
                principalTable: "Trips",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_VacationPlans_Trips_TripId",
                table: "VacationPlans",
                column: "TripId",
                principalTable: "Trips",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Posts_Trips_TripId",
                table: "Posts");

            migrationBuilder.DropForeignKey(
                name: "FK_SavedTrips_Trips_TripId",
                table: "SavedTrips");

            migrationBuilder.DropForeignKey(
                name: "FK_TripComments_Trips_TripId",
                table: "TripComments");

            migrationBuilder.DropForeignKey(
                name: "FK_TripLikes_Trips_TripId",
                table: "TripLikes");

            migrationBuilder.DropForeignKey(
                name: "FK_TripMembers_Trips_TripId",
                table: "TripMembers");

            migrationBuilder.DropForeignKey(
                name: "FK_VacationPlans_Trips_TripId",
                table: "VacationPlans");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Events_NotATrip",
                table: "Events");

            migrationBuilder.AddColumn<bool>(
                name: "IsPublic",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishedAtUtc",
                table: "Events",
                type: "timestamp with time zone",
                nullable: true);

            // Volta a pôr as viagens em Events. O país, a moeda e a descrição não existiam: perdem-se
            migrationBuilder.Sql("""
                INSERT INTO "Events" ("Id", "UserId", "Title", "StartDate", "EndDate", "Type", "Notes",
                                      "IsPublic", "PublishedAtUtc", "CreatedAtUtc", "UpdatedAtUtc")
                SELECT "Id", "UserId", "Title", "StartDate", "EndDate", 'Vacation', "Notes",
                       "IsPublic", "PublishedAtUtc", "CreatedAtUtc", "UpdatedAtUtc"
                FROM "Trips";

                INSERT INTO "VacationPlans" ("TripId", "UserId", "Content", "UpdatedAtUtc")
                SELECT "Id", "UserId", jsonb_build_object('destination', "Destination"), now()
                FROM "Trips" WHERE "Destination" IS NOT NULL
                ON CONFLICT ("TripId") DO UPDATE SET "Content" = "VacationPlans"."Content" || EXCLUDED."Content";
                """);

            migrationBuilder.DropTable(
                name: "Trips");

            migrationBuilder.RenameColumn(
                name: "TripId",
                table: "VacationPlans",
                newName: "EventId");

            migrationBuilder.RenameColumn(
                name: "TripId",
                table: "TripMembers",
                newName: "EventId");

            migrationBuilder.RenameColumn(
                name: "TripId",
                table: "TripLikes",
                newName: "EventId");

            migrationBuilder.RenameColumn(
                name: "TripId",
                table: "TripComments",
                newName: "EventId");

            migrationBuilder.RenameIndex(
                name: "IX_TripComments_TripId_CreatedAtUtc",
                table: "TripComments",
                newName: "IX_TripComments_EventId_CreatedAtUtc");

            migrationBuilder.RenameColumn(
                name: "TripId",
                table: "SavedTrips",
                newName: "EventId");

            migrationBuilder.RenameIndex(
                name: "IX_SavedTrips_TripId",
                table: "SavedTrips",
                newName: "IX_SavedTrips_EventId");

            migrationBuilder.RenameColumn(
                name: "TripId",
                table: "Posts",
                newName: "EventId");

            migrationBuilder.RenameIndex(
                name: "IX_Posts_TripId",
                table: "Posts",
                newName: "IX_Posts_EventId");

            migrationBuilder.CreateIndex(
                name: "IX_Events_IsPublic_PublishedAtUtc",
                table: "Events",
                columns: new[] { "IsPublic", "PublishedAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_Posts_Events_EventId",
                table: "Posts",
                column: "EventId",
                principalTable: "Events",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_SavedTrips_Events_EventId",
                table: "SavedTrips",
                column: "EventId",
                principalTable: "Events",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_TripComments_Events_EventId",
                table: "TripComments",
                column: "EventId",
                principalTable: "Events",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_TripLikes_Events_EventId",
                table: "TripLikes",
                column: "EventId",
                principalTable: "Events",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_TripMembers_Events_EventId",
                table: "TripMembers",
                column: "EventId",
                principalTable: "Events",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_VacationPlans_Events_EventId",
                table: "VacationPlans",
                column: "EventId",
                principalTable: "Events",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
