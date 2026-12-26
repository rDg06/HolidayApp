using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Triply.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TarefasEmTabela : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RouteMode",
                table: "VacationPlans",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Walk");

            migrationBuilder.CreateTable(
                name: "TripTasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Done = table.Column<bool>(type: "boolean", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    AssignedToId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripTasks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TripTasks_AspNetUsers_AssignedToId",
                        column: x => x.AssignedToId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_TripTasks_Trips_TripId",
                        column: x => x.TripId,
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TripTasks_AssignedToId",
                table: "TripTasks",
                column: "AssignedToId");

            migrationBuilder.CreateIndex(
                name: "IX_TripTasks_TripId_SortOrder",
                table: "TripTasks",
                columns: new[] { "TripId", "SortOrder" });

            // O que restava do JSON do plano: as tarefas e a forma de deslocação. Só depois se apaga a coluna.
            migrationBuilder.Sql("""
                INSERT INTO "TripTasks" ("Id", "TripId", "SortOrder", "Text", "Done")
                SELECT gen_random_uuid(), p."TripId", t.position - 1, btrim(t.item->>'text'), COALESCE((t.item->>'done')::boolean, false)
                FROM "VacationPlans" p
                CROSS JOIN LATERAL jsonb_array_elements(
                    CASE WHEN jsonb_typeof(p."Content"->'tasks') = 'array' THEN p."Content"->'tasks' ELSE '[]'::jsonb END) WITH ORDINALITY AS t(item, position)
                WHERE btrim(t.item->>'text') <> '';

                UPDATE "VacationPlans" SET "RouteMode" = "Content"->>'routeMode' WHERE "Content"->>'routeMode' IN ('Car', 'Bike');
                """);

            migrationBuilder.DropColumn(
                name: "Content",
                table: "VacationPlans");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Content",
                table: "VacationPlans",
                type: "jsonb",
                nullable: false,
                defaultValue: "{}");

            // Volta ao JSON. Perdem-se os prazos e os responsáveis.
            migrationBuilder.Sql("""
                UPDATE "VacationPlans" p
                SET "Content" = jsonb_build_object('routeMode', p."RouteMode", 'tasks', COALESCE((
                    SELECT jsonb_agg(jsonb_build_object('text', t."Text", 'done', t."Done") ORDER BY t."SortOrder")
                    FROM "TripTasks" t WHERE t."TripId" = p."TripId"), '[]'::jsonb));
                """);

            migrationBuilder.DropTable(
                name: "TripTasks");

            migrationBuilder.DropColumn(
                name: "RouteMode",
                table: "VacationPlans");
        }
    }
}
