using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class EventSafety : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CupId",
                table: "Audit",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<int>(
                name: "Ceiling",
                table: "AuctionBid",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CounterCupId",
                table: "AspNetUsers",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_Votes_SeasonId_PlayerId",
                table: "Votes",
                columns: new[] { "SeasonId", "PlayerId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Votes_SeasonId_PlayerId",
                table: "Votes");

            migrationBuilder.DropColumn(
                name: "CupId",
                table: "Audit");

            migrationBuilder.DropColumn(
                name: "Ceiling",
                table: "AuctionBid");

            migrationBuilder.DropColumn(
                name: "CounterCupId",
                table: "AspNetUsers");
        }
    }
}
