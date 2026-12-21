using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class GroupStage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GroupNumber",
                table: "Fixtures",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QualifiersPerGroup",
                table: "Fixtures",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GroupNumber",
                table: "Fixtures");

            migrationBuilder.DropColumn(
                name: "QualifiersPerGroup",
                table: "Fixtures");
        }
    }
}
