using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Triply.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Alojamento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TripAccommodations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CheckIn = table.Column<DateOnly>(type: "date", nullable: true),
                    CheckOut = table.Column<DateOnly>(type: "date", nullable: true),
                    Price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    Reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Latitude = table.Column<double>(type: "double precision", nullable: true),
                    Longitude = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripAccommodations", x => x.Id);
                    table.CheckConstraint("CK_TripAccommodations_Location", "(\"Latitude\" IS NULL) = (\"Longitude\" IS NULL)");
                    table.CheckConstraint("CK_TripAccommodations_Stay", "(\"CheckIn\" IS NULL) = (\"CheckOut\" IS NULL) AND \"CheckOut\" >= \"CheckIn\"");
                    table.ForeignKey(
                        name: "FK_TripAccommodations_Trips_TripId",
                        column: x => x.TripId,
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TripAccommodations_TripId_SortOrder",
                table: "TripAccommodations",
                columns: new[] { "TripId", "SortOrder" });

            // O alojamento sai do JSON do plano. A reserva e o ponto no mapa com o mesmo nome (sem contar
            // com maiúsculas e espaços) passam a um só registo; se houver vários iguais, juntam-se por ordem.
            // As datas são as do mapa. O que era diferente nos dois (link, dia da reserva) fica nas notas.
            migrationBuilder.Sql("""
                WITH on_map AS (
                    SELECT p."TripId", a.item, a.position, lower(btrim(a.item->>'name')) AS key,
                           row_number() OVER (PARTITION BY p."TripId", lower(btrim(a.item->>'name')) ORDER BY a.position) AS nth,
                           COALESCE((a.item->>'latitude')::double precision, 0) <> 0
                               OR COALESCE((a.item->>'longitude')::double precision, 0) <> 0 AS located
                    FROM "VacationPlans" p
                    CROSS JOIN LATERAL jsonb_array_elements(
                        CASE WHEN jsonb_typeof(p."Content"->'places') = 'array' THEN p."Content"->'places' ELSE '[]'::jsonb END) WITH ORDINALITY AS a(item, position)
                ), booked AS (
                    SELECT p."TripId", a.item, a.position, lower(btrim(a.item->>'name')) AS key,
                           row_number() OVER (PARTITION BY p."TripId", lower(btrim(a.item->>'name')) ORDER BY a.position) AS nth
                    FROM "VacationPlans" p
                    CROSS JOIN LATERAL jsonb_array_elements(
                        CASE WHEN jsonb_typeof(p."Content"->'bookings') = 'array' THEN p."Content"->'bookings' ELSE '[]'::jsonb END) WITH ORDINALITY AS a(item, position)
                    WHERE COALESCE(a.item->>'type', 'Lodging') = 'Lodging'
                ), joined AS (
                    SELECT COALESCE(m."TripId", b."TripId") AS trip, m.item AS m, b.item AS b, m.position AS m_position, b.position AS b_position,
                           COALESCE(m.located, false) AS located, (b.item->>'date')::date AS booked_on,
                           COALESCE((m.item->>'date')::date, (b.item->>'date')::date) AS check_in,
                           CASE WHEN m.item->>'date' IS NULL THEN (b.item->>'date')::date
                                ELSE GREATEST((m.item->>'date')::date, (m.item->>'endDate')::date) END AS check_out
                    FROM on_map m
                    FULL JOIN booked b ON b."TripId" = m."TripId" AND b.key = m.key AND b.nth = m.nth
                )
                INSERT INTO "TripAccommodations" ("Id", "TripId", "SortOrder", "Name", "CheckIn", "CheckOut", "Price", "Reference", "Url", "Notes", "Latitude", "Longitude")
                SELECT gen_random_uuid(), trip,
                       row_number() OVER (PARTITION BY trip ORDER BY m_position NULLS LAST, b_position) - 1,
                       COALESCE(NULLIF(btrim(COALESCE(m->>'name', b->>'name')), ''), 'Alojamento'),
                       check_in, check_out, (b->>'cost')::numeric, b->>'reference', COALESCE(b->>'url', m->>'url'),
                       NULLIF(concat_ws(chr(10), m->>'notes',
                           CASE WHEN b->>'notes' IS DISTINCT FROM m->>'notes' THEN b->>'notes' END,
                           CASE WHEN b->>'url' <> m->>'url' THEN 'Outro link: ' || (m->>'url') END,
                           CASE WHEN booked_on NOT BETWEEN check_in AND check_out THEN 'Dia da reserva: ' || to_char(booked_on, 'DD/MM/YYYY') END), ''),
                       CASE WHEN located THEN (m->>'latitude')::double precision END,
                       CASE WHEN located THEN (m->>'longitude')::double precision END
                FROM joined;

                UPDATE "VacationPlans" p
                SET "Content" = (p."Content" - 'places') || jsonb_build_object('bookings', COALESCE((
                    SELECT jsonb_agg(a.item ORDER BY a.position)
                    FROM jsonb_array_elements(
                        CASE WHEN jsonb_typeof(p."Content"->'bookings') = 'array' THEN p."Content"->'bookings' ELSE '[]'::jsonb END) WITH ORDINALITY AS a(item, position)
                    WHERE COALESCE(a.item->>'type', 'Lodging') <> 'Lodging'), '[]'::jsonb));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Volta ao JSON: a estadia e o mapa para os locais, a referência e o preço para as reservas.
            // Quem tem as duas coisas fica nas duas listas. Perde-se a morada, que não existia.
            migrationBuilder.Sql("""
                WITH lodging AS (
                    SELECT a.*, a."Latitude" IS NOT NULL OR a."CheckOut" > a."CheckIn" AS as_place,
                           a."Price" IS NOT NULL OR a."Reference" IS NOT NULL AS has_booking
                    FROM "TripAccommodations" a
                )
                UPDATE "VacationPlans" p
                SET "Content" = p."Content" || jsonb_build_object(
                    'places', COALESCE((
                        SELECT jsonb_agg(jsonb_build_object('name', l."Name", 'kind', 'Lodging', 'isLodging', true, 'date', l."CheckIn", 'endDate', l."CheckOut",
                                                            'latitude', l."Latitude", 'longitude', l."Longitude", 'notes', l."Notes", 'url', l."Url", 'visited', false) ORDER BY l."SortOrder")
                        FROM lodging l WHERE l."TripId" = p."TripId" AND l.as_place), '[]'::jsonb),
                    'bookings', COALESCE(p."Content"->'bookings', '[]'::jsonb) || COALESCE((
                        SELECT jsonb_agg(jsonb_build_object('type', 'Lodging', 'name', l."Name", 'date', l."CheckIn", 'reference', l."Reference", 'cost', l."Price",
                                                            'url', l."Url", 'notes', CASE WHEN l.as_place IS NOT TRUE THEN l."Notes" END) ORDER BY l."SortOrder")
                        FROM lodging l WHERE l."TripId" = p."TripId" AND (l.has_booking OR l.as_place IS NOT TRUE)), '[]'::jsonb));
                """);

            migrationBuilder.DropTable(
                name: "TripAccommodations");
        }
    }
}
