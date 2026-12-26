using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Triply.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Despesas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TripBudgets",
                columns: table => new
                {
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    Category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripBudgets", x => new { x.TripId, x.Category });
                    table.CheckConstraint("CK_TripBudgets_Amount", "\"Amount\" >= 0");
                    table.ForeignKey(
                        name: "FK_TripBudgets_Trips_TripId",
                        column: x => x.TripId,
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TripExpenses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    PaidById = table.Column<Guid>(type: "uuid", nullable: true),
                    Category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Description = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Rate = table.Column<decimal>(type: "numeric(18,8)", precision: 18, scale: 8, nullable: true),
                    Date = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripExpenses", x => x.Id);
                    table.CheckConstraint("CK_TripExpenses_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_TripExpenses_Rate", "\"Rate\" > 0");
                    table.ForeignKey(
                        name: "FK_TripExpenses_AspNetUsers_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_TripExpenses_AspNetUsers_PaidById",
                        column: x => x.PaidById,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_TripExpenses_Trips_TripId",
                        column: x => x.TripId,
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TripExpenses_CreatedById",
                table: "TripExpenses",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_TripExpenses_PaidById",
                table: "TripExpenses",
                column: "PaidById");

            migrationBuilder.CreateIndex(
                name: "IX_TripExpenses_TripId_Date",
                table: "TripExpenses",
                columns: new[] { "TripId", "Date" });

            // As despesas saem do JSON do plano. O "previsto" de cada linha soma-se por categoria e as
            // descrições ficam nas notas. As reservas contavam como previstas: entram no orçamento das
            // viagens que o tinham, para o que sobra continuar a ser o mesmo. O "real" passa a despesa.
            migrationBuilder.Sql("""
                WITH planned AS (
                    SELECT p."TripId", COALESCE(e.item->>'category', 'Other') AS category, (e.item->>'planned')::numeric AS amount,
                           NULLIF(btrim(e.item->>'description'), '') AS description, e.position,
                           count(*) OVER (PARTITION BY p."TripId", COALESCE(e.item->>'category', 'Other')) AS lines
                    FROM "VacationPlans" p
                    CROSS JOIN LATERAL jsonb_array_elements(
                        CASE WHEN jsonb_typeof(p."Content"->'expenses') = 'array' THEN p."Content"->'expenses' ELSE '[]'::jsonb END) WITH ORDINALITY AS e(item, position)
                    WHERE (e.item->>'planned')::numeric > 0
                ), booked AS (
                    SELECT p."TripId", CASE b.item->>'type' WHEN 'Flight' THEN 'Flights' WHEN 'Transport' THEN 'Transport' WHEN 'Activity' THEN 'Activities' ELSE 'Other' END AS category,
                           (b.item->>'cost')::numeric AS amount
                    FROM "VacationPlans" p
                    CROSS JOIN LATERAL jsonb_array_elements(
                        CASE WHEN jsonb_typeof(p."Content"->'bookings') = 'array' THEN p."Content"->'bookings' ELSE '[]'::jsonb END) AS b(item)
                    WHERE (b.item->>'cost')::numeric > 0
                    UNION ALL
                    SELECT "TripId", 'Lodging', "Price" FROM "TripAccommodations" WHERE "Price" > 0
                )
                INSERT INTO "TripBudgets" ("TripId", "Category", "Amount", "Notes")
                SELECT "TripId", category, sum(amount), left(string_agg(note, '; ' ORDER BY position), 2000)
                FROM (
                    SELECT "TripId", category, amount, position,
                           CASE WHEN lines > 1 THEN description || ' ' || trim_scale(amount) ELSE description END AS note
                    FROM planned
                    UNION ALL
                    SELECT "TripId", category, amount, 0, NULL FROM booked WHERE "TripId" IN (SELECT "TripId" FROM planned)
                ) AS lines
                GROUP BY "TripId", category;

                INSERT INTO "TripExpenses" ("Id", "TripId", "Category", "Description", "Amount", "Currency", "CreatedAtUtc")
                SELECT gen_random_uuid(), t."Id", COALESCE(e.item->>'category', 'Other'), NULLIF(btrim(e.item->>'description'), ''),
                       round((e.item->>'actual')::numeric, 2), t."Currency", p."UpdatedAtUtc" - e.position * interval '1 millisecond'
                FROM "VacationPlans" p
                JOIN "Trips" t ON t."Id" = p."TripId"
                CROSS JOIN LATERAL jsonb_array_elements(
                    CASE WHEN jsonb_typeof(p."Content"->'expenses') = 'array' THEN p."Content"->'expenses' ELSE '[]'::jsonb END) WITH ORDINALITY AS e(item, position)
                WHERE round((e.item->>'actual')::numeric, 2) > 0;

                UPDATE "VacationPlans" SET "Content" = "Content" - 'expenses';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Volta tudo ao JSON, na moeda da viagem. Perdem-se a moeda original, o dia e quem pagou. A
            // versão anterior não conhece os voos como categoria: passam para os transportes.
            migrationBuilder.Sql("""
                WITH booked AS (
                    SELECT p."TripId", CASE b.item->>'type' WHEN 'Flight' THEN 'Transport' WHEN 'Transport' THEN 'Transport' WHEN 'Activity' THEN 'Activities' ELSE 'Other' END AS category,
                           (b.item->>'cost')::numeric AS amount
                    FROM "VacationPlans" p
                    CROSS JOIN LATERAL jsonb_array_elements(
                        CASE WHEN jsonb_typeof(p."Content"->'bookings') = 'array' THEN p."Content"->'bookings' ELSE '[]'::jsonb END) AS b(item)
                    WHERE (b.item->>'cost')::numeric > 0
                    UNION ALL
                    SELECT "TripId", 'Lodging', "Price" FROM "TripAccommodations" WHERE "Price" > 0
                ), lines AS (
                    SELECT b."TripId", 0 AS part, b.category, b.notes AS description, b.amount - COALESCE(r.amount, 0) AS planned, NULL::numeric AS actual, now() AS at
                    FROM (SELECT "TripId", CASE "Category" WHEN 'Flights' THEN 'Transport' ELSE "Category" END AS category,
                                 sum("Amount") AS amount, string_agg("Notes", '; ' ORDER BY "Category") AS notes
                          FROM "TripBudgets" GROUP BY 1, 2) AS b
                    LEFT JOIN (SELECT "TripId", category, sum(amount) AS amount FROM booked GROUP BY 1, 2) AS r
                        ON r."TripId" = b."TripId" AND r.category = b.category
                    WHERE b.amount > COALESCE(r.amount, 0)
                    UNION ALL
                    SELECT e."TripId", 1, CASE e."Category" WHEN 'Flights' THEN 'Transport' ELSE e."Category" END, e."Description", NULL,
                           CASE WHEN e."Currency" = t."Currency" THEN e."Amount" ELSE round(e."Amount" * COALESCE(e."Rate", 1), 2) END, e."CreatedAtUtc"
                    FROM "TripExpenses" e JOIN "Trips" t ON t."Id" = e."TripId"
                )
                INSERT INTO "VacationPlans" ("TripId", "UserId", "Content", "UpdatedAtUtc")
                SELECT t."Id", t."UserId", jsonb_build_object('expenses', jsonb_agg(
                           jsonb_build_object('category', l.category, 'description', l.description, 'planned', l.planned, 'actual', l.actual) ORDER BY l.part, l.at DESC)), now()
                FROM lines l JOIN "Trips" t ON t."Id" = l."TripId"
                GROUP BY t."Id", t."UserId"
                ON CONFLICT ("TripId") DO UPDATE SET "Content" = "VacationPlans"."Content" || EXCLUDED."Content";
                """);

            migrationBuilder.DropTable(
                name: "TripBudgets");

            migrationBuilder.DropTable(
                name: "TripExpenses");
        }
    }
}
