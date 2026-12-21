using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class MatchHonours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AssistId",
                table: "MatchEvent",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AssistName",
                table: "MatchEvent",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AwardId",
                table: "Fixtures",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AssistId",
                table: "MatchEvent");

            migrationBuilder.DropColumn(
                name: "AssistName",
                table: "MatchEvent");

            migrationBuilder.DropColumn(
                name: "AwardId",
                table: "Fixtures");
        }
    }
}
