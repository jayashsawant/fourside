using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class AdminManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BasePrice",
                table: "Settings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BidIncrement",
                table: "Settings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TeamBudget",
                table: "Settings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AuctionNumber",
                table: "Players",
                type: "integer",
                nullable: false,
                defaultValue: 0)
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

            migrationBuilder.AddColumn<Guid>(
                name: "FranchiseId",
                table: "Players",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "Photo",
                table: "Players",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhotoType",
                table: "Players",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "Logo",
                table: "Franchises",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LogoType",
                table: "Franchises",
                type: "text",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "Settings",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000002"),
                columns: new[] { "BasePrice", "BidIncrement", "TeamBudget" },
                values: new object[] { null, null, null });

            migrationBuilder.CreateIndex(
                name: "IX_Players_AuctionNumber",
                table: "Players",
                column: "AuctionNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Players_FranchiseId",
                table: "Players",
                column: "FranchiseId");

            migrationBuilder.AddForeignKey(
                name: "FK_Players_Franchises_FranchiseId",
                table: "Players",
                column: "FranchiseId",
                principalTable: "Franchises",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Players_Franchises_FranchiseId",
                table: "Players");

            migrationBuilder.DropIndex(
                name: "IX_Players_AuctionNumber",
                table: "Players");

            migrationBuilder.DropIndex(
                name: "IX_Players_FranchiseId",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "BasePrice",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "BidIncrement",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "TeamBudget",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "AuctionNumber",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "FranchiseId",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "Photo",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "PhotoType",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "Logo",
                table: "Franchises");

            migrationBuilder.DropColumn(
                name: "LogoType",
                table: "Franchises");
        }
    }
}
