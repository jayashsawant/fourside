using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class TournamentPlayoffs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Fixtures_TournamentId_HomeId_AwayId",
                table: "Fixtures");

            migrationBuilder.AddColumn<int>(
                name: "AwayPenalties",
                table: "Fixtures",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HomePenalties",
                table: "Fixtures",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Stage",
                table: "Fixtures",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "League");

            migrationBuilder.CreateIndex(
                name: "IX_Fixtures_TournamentId_Stage_HomeId_AwayId",
                table: "Fixtures",
                columns: new[] { "TournamentId", "Stage", "HomeId", "AwayId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Fixtures_TournamentId_Stage_HomeId_AwayId",
                table: "Fixtures");

            migrationBuilder.DropColumn(
                name: "AwayPenalties",
                table: "Fixtures");

            migrationBuilder.DropColumn(
                name: "HomePenalties",
                table: "Fixtures");

            migrationBuilder.DropColumn(
                name: "Stage",
                table: "Fixtures");

            migrationBuilder.CreateIndex(
                name: "IX_Fixtures_TournamentId_HomeId_AwayId",
                table: "Fixtures",
                columns: new[] { "TournamentId", "HomeId", "AwayId" },
                unique: true);
        }
    }
}
