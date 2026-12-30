using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Testalume.Migrations
{
    /// <inheritdoc />
    public partial class VersionTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VersionTerms",
                columns: table => new
                {
                    ResourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    TermId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VersionTerms", x => new { x.ResourceId, x.VersionNumber, x.TermId });
                    table.ForeignKey(
                        name: "FK_VersionTerms_ResourceVersions_ResourceId_VersionNumber",
                        columns: x => new { x.ResourceId, x.VersionNumber },
                        principalTable: "ResourceVersions",
                        principalColumns: new[] { "ResourceId", "Number" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VersionTerms_TaxonomyTerms_TermId",
                        column: x => x.TermId,
                        principalTable: "TaxonomyTerms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VersionTerms_TermId",
                table: "VersionTerms",
                column: "TermId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VersionTerms");
        }
    }
}
