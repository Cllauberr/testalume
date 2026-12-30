using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Testalume.Migrations
{
    /// <inheritdoc />
    public partial class TestCaseObjectiveTypeAndRisk : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Objective",
                table: "TestCaseDetails",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Risk",
                table: "TestCaseDetails",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TestType",
                table: "TestCaseDetails",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Objective",
                table: "TestCaseDetails");

            migrationBuilder.DropColumn(
                name: "Risk",
                table: "TestCaseDetails");

            migrationBuilder.DropColumn(
                name: "TestType",
                table: "TestCaseDetails");
        }
    }
}
