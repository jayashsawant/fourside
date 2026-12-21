using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class SeasonArchive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Archive",
                table: "Tournaments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Archived",
                table: "Lots",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "Archived",
                table: "Fixtures",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Older previews allowed approval above the advertised limit. Keep every approved club.
            migrationBuilder.Sql("""UPDATE "Settings" SET "MaxTeams" = GREATEST("MaxTeams", (SELECT count(*)::integer FROM "Franchises")) WHERE "MaxTeams" < (SELECT count(*) FROM "Franchises");""");

            migrationBuilder.UpdateData(
                table: "Tournaments",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000001"),
                column: "Archive",
                value: null);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Archive",
                table: "Tournaments");

            migrationBuilder.DropColumn(
                name: "Archived",
                table: "Lots");

            migrationBuilder.DropColumn(
                name: "Archived",
                table: "Fixtures");
        }
    }
}
