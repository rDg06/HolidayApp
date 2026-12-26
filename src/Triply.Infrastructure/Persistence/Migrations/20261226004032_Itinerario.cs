using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Triply.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Itinerario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TripActivities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Latitude = table.Column<double>(type: "double precision", nullable: true),
                    Longitude = table.Column<double>(type: "double precision", nullable: true),
                    StartTime = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    EndTime = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Visited = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripActivities", x => x.Id);
                    table.CheckConstraint("CK_TripActivities_Location", "(\"Latitude\" IS NULL) = (\"Longitude\" IS NULL)");
                    table.CheckConstraint("CK_TripActivities_NotLodging", "\"Kind\" <> 'Lodging'");
                    table.CheckConstraint("CK_TripActivities_Times", "\"EndTime\" IS NULL OR \"StartTime\" IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_TripActivities_Trips_TripId",
                        column: x => x.TripId,
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TripDays",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Place = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripDays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TripDays_Trips_TripId",
                        column: x => x.TripId,
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TripActivities_TripId_SortOrder",
                table: "TripActivities",
                columns: new[] { "TripId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_TripDays_TripId_Date",
                table: "TripDays",
                columns: new[] { "TripId", "Date" },
                unique: true);

            // Os dias e as atividades saem do JSON do plano. O alojamento e o resto ficam lá.
            migrationBuilder.Sql("""
                INSERT INTO "TripDays" ("Id", "TripId", "Date", "Place", "Notes")
                SELECT DISTINCT ON (t."Id", (d.item->>'date')::date)
                       gen_random_uuid(), t."Id", (d.item->>'date')::date,
                       NULLIF(btrim(d.item->>'place'), ''), NULLIF(btrim(d.item->>'activities'), '')
                FROM "VacationPlans" p
                JOIN "Trips" t ON t."Id" = p."TripId"
                CROSS JOIN LATERAL jsonb_array_elements(
                    CASE WHEN jsonb_typeof(p."Content"->'days') = 'array' THEN p."Content"->'days' ELSE '[]'::jsonb END) AS d(item)
                WHERE (d.item->>'date')::date BETWEEN t."StartDate" AND t."EndDate"
                  AND (NULLIF(btrim(d.item->>'place'), '') IS NOT NULL OR NULLIF(btrim(d.item->>'activities'), '') IS NOT NULL);

                -- Os planos mais antigos não têm "kind": só "isLodging", ou nada numa visita.
                -- As coordenadas 0,0 queriam dizer "sem sítio no mapa".
                INSERT INTO "TripActivities" ("Id", "TripId", "Date", "SortOrder", "Title", "Kind", "Latitude", "Longitude", "Notes", "Url", "Visited")
                SELECT gen_random_uuid(), p."TripId", (a.item->>'date')::date, a.position - 1, a.item->>'name', COALESCE(a.item->>'kind', 'Visit'),
                       CASE WHEN l.located THEN (a.item->>'latitude')::double precision END,
                       CASE WHEN l.located THEN (a.item->>'longitude')::double precision END,
                       a.item->>'notes', a.item->>'url', COALESCE((a.item->>'visited')::boolean, false)
                FROM "VacationPlans" p
                CROSS JOIN LATERAL jsonb_array_elements(
                    CASE WHEN jsonb_typeof(p."Content"->'places') = 'array' THEN p."Content"->'places' ELSE '[]'::jsonb END) WITH ORDINALITY AS a(item, position)
                CROSS JOIN LATERAL (SELECT COALESCE((a.item->>'latitude')::double precision, 0) <> 0
                                        OR COALESCE((a.item->>'longitude')::double precision, 0) <> 0 AS located) AS l
                WHERE COALESCE(a.item->>'kind', CASE WHEN a.item->>'isLodging' = 'true' THEN 'Lodging' ELSE 'Visit' END) <> 'Lodging';

                UPDATE "VacationPlans" p
                SET "Content" = (p."Content" - 'days') || jsonb_build_object('places', COALESCE((
                    SELECT jsonb_agg(a.item ORDER BY a.position)
                    FROM jsonb_array_elements(
                        CASE WHEN jsonb_typeof(p."Content"->'places') = 'array' THEN p."Content"->'places' ELSE '[]'::jsonb END) WITH ORDINALITY AS a(item, position)
                    WHERE COALESCE(a.item->>'kind', CASE WHEN a.item->>'isLodging' = 'true' THEN 'Lodging' ELSE 'Visit' END) = 'Lodging'), '[]'::jsonb));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Tudo volta ao JSON. Perdem-se as horas, que não existiam. O que não está no mapa fica
            // com as coordenadas 0,0, porque o formato antigo não aceitava a falta delas.
            migrationBuilder.Sql("""
                UPDATE "VacationPlans" p
                SET "Content" = p."Content" || jsonb_build_object(
                    'days', COALESCE((
                        SELECT jsonb_agg(jsonb_build_object('date', d."Date", 'place', d."Place", 'activities', d."Notes") ORDER BY d."Date")
                        FROM "TripDays" d WHERE d."TripId" = p."TripId"), '[]'::jsonb),
                    'places', COALESCE((
                        SELECT jsonb_agg(l.item || jsonb_build_object('latitude', COALESCE((l.item->>'latitude')::double precision, 0),
                                                                      'longitude', COALESCE((l.item->>'longitude')::double precision, 0)) ORDER BY l.position)
                        FROM jsonb_array_elements(
                            CASE WHEN jsonb_typeof(p."Content"->'places') = 'array' THEN p."Content"->'places' ELSE '[]'::jsonb END) WITH ORDINALITY AS l(item, position)), '[]'::jsonb)
                    || COALESCE((
                        SELECT jsonb_agg(jsonb_build_object('name', a."Title", 'kind', a."Kind", 'date', a."Date",
                                                            'latitude', COALESCE(a."Latitude", 0), 'longitude', COALESCE(a."Longitude", 0),
                                                            'notes', a."Notes", 'url', a."Url", 'visited', a."Visited") ORDER BY a."SortOrder")
                        FROM "TripActivities" a WHERE a."TripId" = p."TripId"), '[]'::jsonb));
                """);

            migrationBuilder.DropTable(
                name: "TripActivities");

            migrationBuilder.DropTable(
                name: "TripDays");
        }
    }
}
