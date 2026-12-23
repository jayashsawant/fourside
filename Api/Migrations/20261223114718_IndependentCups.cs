using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class IndependentCups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Registrations_TransactionId",
                table: "Registrations");

            migrationBuilder.DropIndex(
                name: "IX_Registrations_UserId",
                table: "Registrations");

            migrationBuilder.DropIndex(
                name: "IX_Players_AuctionNumber",
                table: "Players");

            migrationBuilder.DropIndex(
                name: "IX_Players_UserId",
                table: "Players");

            migrationBuilder.DropIndex(
                name: "IX_Owners_UserId",
                table: "Owners");

            migrationBuilder.DropIndex(
                name: "IX_Franchises_OwnerUserId",
                table: "Franchises");

            migrationBuilder.AddColumn<Guid>(
                name: "CupId",
                table: "Tournaments",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTime>(
                name: "AuctionAt",
                table: "Settings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AutoDelay",
                table: "Settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "CupId",
                table: "Settings",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "DelayWarning",
                table: "Settings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Demo",
                table: "Settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "CupId",
                table: "Registrations",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<bool>(
                name: "IsDemo",
                table: "Registrations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "CupId",
                table: "Players",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CupId",
                table: "Owners",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CupId",
                table: "Lots",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CupId",
                table: "Franchises",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "Pattern",
                table: "Franchises",
                type: "text",
                nullable: false,
                defaultValue: "Solid");

            migrationBuilder.AddColumn<string>(
                name: "Shirt",
                table: "Franchises",
                type: "text",
                nullable: false,
                defaultValue: "#14573f");

            migrationBuilder.AddColumn<string>(
                name: "Trim",
                table: "Franchises",
                type: "text",
                nullable: false,
                defaultValue: "#d8fc72");

            migrationBuilder.AddColumn<Guid>(
                name: "CupId",
                table: "Fixtures",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateTable(
                name: "Bulletins",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                    Home = table.Column<Guid>(type: "uuid", nullable: true),
                    Away = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false),
                    Image = table.Column<byte[]>(type: "bytea", nullable: true),
                    Mime = table.Column<string>(type: "text", nullable: true),
                    Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CupId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Bulletins", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Ledger",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Memo = table.Column<string>(type: "text", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric", nullable: false),
                    Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CupId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Ledger", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Reads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Through = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CupId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reads", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Votes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlayerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CupId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Votes", x => x.Id);
                });

            migrationBuilder.UpdateData(
                table: "Settings",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000002"),
                columns: new[] { "AuctionAt", "AutoDelay", "CupId", "DelayWarning", "Demo" },
                values: new object[] { null, false, new Guid("00000000-0000-0000-0000-000000000000"), null, false });

            migrationBuilder.UpdateData(
                table: "Tournaments",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000001"),
                column: "CupId",
                value: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_Tournaments_CupId",
                table: "Tournaments",
                column: "CupId");

            migrationBuilder.CreateIndex(
                name: "IX_Settings_CupId",
                table: "Settings",
                column: "CupId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Registrations_CupId_TransactionId",
                table: "Registrations",
                columns: new[] { "CupId", "TransactionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Registrations_CupId_UserId",
                table: "Registrations",
                columns: new[] { "CupId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Registrations_UserId",
                table: "Registrations",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Players_CupId_AuctionNumber",
                table: "Players",
                columns: new[] { "CupId", "AuctionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Players_CupId_UserId",
                table: "Players",
                columns: new[] { "CupId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Players_UserId",
                table: "Players",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Owners_CupId_UserId",
                table: "Owners",
                columns: new[] { "CupId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Owners_UserId",
                table: "Owners",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Franchises_CupId_OwnerUserId",
                table: "Franchises",
                columns: new[] { "CupId", "OwnerUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Franchises_OwnerUserId",
                table: "Franchises",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Bulletins_CupId_SeasonId_Created",
                table: "Bulletins",
                columns: new[] { "CupId", "SeasonId", "Created" });

            migrationBuilder.CreateIndex(
                name: "IX_Ledger_CupId_RequestId",
                table: "Ledger",
                columns: new[] { "CupId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reads_CupId_UserId",
                table: "Reads",
                columns: new[] { "CupId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Votes_SeasonId_UserId",
                table: "Votes",
                columns: new[] { "SeasonId", "UserId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Bulletins");

            migrationBuilder.DropTable(
                name: "Ledger");

            migrationBuilder.DropTable(
                name: "Reads");

            migrationBuilder.DropTable(
                name: "Votes");

            migrationBuilder.DropIndex(
                name: "IX_Tournaments_CupId",
                table: "Tournaments");

            migrationBuilder.DropIndex(
                name: "IX_Settings_CupId",
                table: "Settings");

            migrationBuilder.DropIndex(
                name: "IX_Registrations_CupId_TransactionId",
                table: "Registrations");

            migrationBuilder.DropIndex(
                name: "IX_Registrations_CupId_UserId",
                table: "Registrations");

            migrationBuilder.DropIndex(
                name: "IX_Registrations_UserId",
                table: "Registrations");

            migrationBuilder.DropIndex(
                name: "IX_Players_CupId_AuctionNumber",
                table: "Players");

            migrationBuilder.DropIndex(
                name: "IX_Players_CupId_UserId",
                table: "Players");

            migrationBuilder.DropIndex(
                name: "IX_Players_UserId",
                table: "Players");

            migrationBuilder.DropIndex(
                name: "IX_Owners_CupId_UserId",
                table: "Owners");

            migrationBuilder.DropIndex(
                name: "IX_Owners_UserId",
                table: "Owners");

            migrationBuilder.DropIndex(
                name: "IX_Franchises_CupId_OwnerUserId",
                table: "Franchises");

            migrationBuilder.DropIndex(
                name: "IX_Franchises_OwnerUserId",
                table: "Franchises");

            migrationBuilder.DropColumn(
                name: "CupId",
                table: "Tournaments");

            migrationBuilder.DropColumn(
                name: "AuctionAt",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "AutoDelay",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "CupId",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "DelayWarning",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "Demo",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "CupId",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "IsDemo",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "CupId",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "CupId",
                table: "Owners");

            migrationBuilder.DropColumn(
                name: "CupId",
                table: "Lots");

            migrationBuilder.DropColumn(
                name: "CupId",
                table: "Franchises");

            migrationBuilder.DropColumn(
                name: "Pattern",
                table: "Franchises");

            migrationBuilder.DropColumn(
                name: "Shirt",
                table: "Franchises");

            migrationBuilder.DropColumn(
                name: "Trim",
                table: "Franchises");

            migrationBuilder.DropColumn(
                name: "CupId",
                table: "Fixtures");

            migrationBuilder.CreateIndex(
                name: "IX_Registrations_TransactionId",
                table: "Registrations",
                column: "TransactionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Registrations_UserId",
                table: "Registrations",
                column: "UserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Players_AuctionNumber",
                table: "Players",
                column: "AuctionNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Players_UserId",
                table: "Players",
                column: "UserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Owners_UserId",
                table: "Owners",
                column: "UserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Franchises_OwnerUserId",
                table: "Franchises",
                column: "OwnerUserId",
                unique: true);
        }
    }
}
