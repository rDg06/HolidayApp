using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Triply.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CapaDaViagem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CoverKey",
                table: "Trips",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CoverThumbnailKey",
                table: "Trips",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Trips_CoverKey",
                table: "Trips",
                column: "CoverKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Trips_CoverThumbnailKey",
                table: "Trips",
                column: "CoverThumbnailKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Trips_CoverKey",
                table: "Trips");

            migrationBuilder.DropIndex(
                name: "IX_Trips_CoverThumbnailKey",
                table: "Trips");

            migrationBuilder.DropColumn(
                name: "CoverKey",
                table: "Trips");

            migrationBuilder.DropColumn(
                name: "CoverThumbnailKey",
                table: "Trips");
        }
    }
}
