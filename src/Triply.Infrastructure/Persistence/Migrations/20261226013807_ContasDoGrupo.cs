using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Triply.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ContasDoGrupo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TripExpenses_AspNetUsers_PaidById",
                table: "TripExpenses");

            migrationBuilder.DropIndex(
                name: "IX_TripExpenses_PaidById",
                table: "TripExpenses");

            migrationBuilder.AddColumn<List<Guid>>(
                name: "SplitBetween",
                table: "TripExpenses",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<Guid>(
                name: "PaidById",
                table: "TripAccommodations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<List<Guid>>(
                name: "SplitBetween",
                table: "TripAccommodations",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.CreateTable(
                name: "TripBookings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: true),
                    Price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    Reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PaidById = table.Column<Guid>(type: "uuid", nullable: true),
                    SplitBetween = table.Column<List<Guid>>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripBookings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TripBookings_Trips_TripId",
                        column: x => x.TripId,
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TripPayments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromId = table.Column<Guid>(type: "uuid", nullable: false),
                    ToId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripPayments", x => x.Id);
                    table.CheckConstraint("CK_TripPayments_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_TripPayments_People", "\"FromId\" <> \"ToId\"");
                    table.ForeignKey(
                        name: "FK_TripPayments_AspNetUsers_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_TripPayments_Trips_TripId",
                        column: x => x.TripId,
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TripBookings_TripId_SortOrder",
                table: "TripBookings",
                columns: new[] { "TripId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_TripPayments_CreatedById",
                table: "TripPayments",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_TripPayments_TripId",
                table: "TripPayments",
                column: "TripId");

            // As reservas saem do JSON do plano. Ainda não dizem quem pagou, por isso não entram nas contas.
            migrationBuilder.Sql("""
                INSERT INTO "TripBookings" ("Id", "TripId", "SortOrder", "Type", "Name", "Date", "Price", "Reference", "Url", "Notes")
                SELECT gen_random_uuid(), p."TripId", b.position - 1, COALESCE(b.item->>'type', 'Flight'),
                       COALESCE(NULLIF(btrim(b.item->>'name'), ''), 'Reserva'), (b.item->>'date')::date, round((b.item->>'cost')::numeric, 2),
                       b.item->>'reference', b.item->>'url', b.item->>'notes'
                FROM "VacationPlans" p
                CROSS JOIN LATERAL jsonb_array_elements(
                    CASE WHEN jsonb_typeof(p."Content"->'bookings') = 'array' THEN p."Content"->'bookings' ELSE '[]'::jsonb END) WITH ORDINALITY AS b(item, position);

                UPDATE "VacationPlans" SET "Content" = "Content" - 'bookings';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // As reservas voltam ao JSON. Perdem-se as divisões, quem pagou as reservas e os pagamentos. As
            // despesas de contas apagadas ficam sem quem pagou, porque a foreign key volta a existir.
            migrationBuilder.Sql("""
                UPDATE "VacationPlans" p
                SET "Content" = p."Content" || jsonb_build_object('bookings', COALESCE((
                    SELECT jsonb_agg(jsonb_build_object('type', b."Type", 'name', b."Name", 'date', b."Date", 'cost', b."Price",
                                                        'reference', b."Reference", 'url', b."Url", 'notes', b."Notes") ORDER BY b."SortOrder")
                    FROM "TripBookings" b WHERE b."TripId" = p."TripId"), '[]'::jsonb));

                UPDATE "TripExpenses" e SET "PaidById" = NULL
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = e."PaidById");
                """);

            migrationBuilder.DropTable(
                name: "TripBookings");

            migrationBuilder.DropTable(
                name: "TripPayments");

            migrationBuilder.DropColumn(
                name: "SplitBetween",
                table: "TripExpenses");

            migrationBuilder.DropColumn(
                name: "PaidById",
                table: "TripAccommodations");

            migrationBuilder.DropColumn(
                name: "SplitBetween",
                table: "TripAccommodations");

            migrationBuilder.CreateIndex(
                name: "IX_TripExpenses_PaidById",
                table: "TripExpenses",
                column: "PaidById");

            migrationBuilder.AddForeignKey(
                name: "FK_TripExpenses_AspNetUsers_PaidById",
                table: "TripExpenses",
                column: "PaidById",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
