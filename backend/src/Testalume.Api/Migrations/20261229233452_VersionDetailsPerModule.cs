using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Testalume.Migrations
{
    /// <inheritdoc />
    public partial class VersionDetailsPerModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TestCaseDetails",
                columns: table => new
                {
                    ResourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    Priority = table.Column<string>(type: "text", nullable: false),
                    Preconditions = table.Column<List<string>>(type: "text[]", nullable: false),
                    Steps = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TestCaseDetails", x => new { x.ResourceId, x.VersionNumber });
                    table.ForeignKey(
                        name: "FK_TestCaseDetails_ResourceVersions_ResourceId_VersionNumber",
                        columns: x => new { x.ResourceId, x.VersionNumber },
                        principalTable: "ResourceVersions",
                        principalColumns: new[] { "ResourceId", "Number" },
                        onDelete: ReferentialAction.Restrict);
                });

            // Passos ausentes e lista vazia têm o mesmo significado; a coluna nova não aceita nulo.
            migrationBuilder.Sql("""
                INSERT INTO "TestCaseDetails" ("ResourceId", "VersionNumber", "Priority", "Preconditions", "Steps")
                SELECT "ResourceId", "Number", "Priority", "Preconditions", COALESCE("Steps", '[]')
                FROM "ResourceVersions";
                """);

            migrationBuilder.DropColumn(
                name: "Preconditions",
                table: "ResourceVersions");

            migrationBuilder.DropColumn(
                name: "Priority",
                table: "ResourceVersions");

            migrationBuilder.DropColumn(
                name: "Steps",
                table: "ResourceVersions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "Preconditions",
                table: "ResourceVersions",
                type: "text[]",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Priority",
                table: "ResourceVersions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Steps",
                table: "ResourceVersions",
                type: "jsonb",
                nullable: true);

            // O modelo antigo só guarda casos de teste: havendo versão de outro módulo, SET NOT NULL falha e nada muda.
            migrationBuilder.Sql("""
                UPDATE "ResourceVersions" v
                SET "Preconditions" = d."Preconditions", "Priority" = d."Priority", "Steps" = d."Steps"
                FROM "TestCaseDetails" d
                WHERE d."ResourceId" = v."ResourceId" AND d."VersionNumber" = v."Number";

                ALTER TABLE "ResourceVersions"
                    ALTER COLUMN "Preconditions" SET NOT NULL,
                    ALTER COLUMN "Priority" SET NOT NULL;
                """);

            migrationBuilder.DropTable(
                name: "TestCaseDetails");
        }
    }
}
