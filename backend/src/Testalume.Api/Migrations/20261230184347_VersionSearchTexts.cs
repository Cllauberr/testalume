using System;
using System.Linq;
using System.Text;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Testalume.Migrations
{
    /// <inheritdoc />
    public partial class VersionSearchTexts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.CreateTable(
                name: "VersionSearchTexts",
                columns: table => new
                {
                    ResourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VersionSearchTexts", x => new { x.ResourceId, x.VersionNumber });
                    table.ForeignKey(
                        name: "FK_VersionSearchTexts_ResourceVersions_ResourceId_VersionNumber",
                        columns: x => new { x.ResourceId, x.VersionNumber },
                        principalTable: "ResourceVersions",
                        principalColumns: new[] { "ResourceId", "Number" },
                        onDelete: ReferentialAction.Restrict);
                });

            // O resultado de lower() depende do sistema e do idioma do banco; esta tabela é a da API.
            var upper = Enumerable.Range(0, 0x110000).Where(Rune.IsValid).Select(code => new Rune(code))
                .Where(rune => Rune.ToLowerInvariant(rune) != rune).ToList();
            var from = string.Concat(upper);
            var to = string.Concat(upper.Select(Rune.ToLowerInvariant));

            // Mesma regra com que a API monta e normaliza o texto.
            migrationBuilder.Sql($"""
                INSERT INTO "VersionSearchTexts" ("ResourceId", "VersionNumber", "Text")
                SELECT v."ResourceId", v."Number", translate(regexp_replace(
                    normalize(replace(array_to_string(
                        ARRAY[v."Title", v."Summary"]::text[] || d."Preconditions" || ARRAY(
                            SELECT field.value
                            FROM jsonb_array_elements(d."Steps") AS step (value)
                            CROSS JOIN LATERAL (VALUES (1, step.value ->> 'Action'), (2, step.value ->> 'ExpectedResult'))
                                AS field (position, value)
                            ORDER BY (step.value ->> 'Order')::int, field.position),
                        E'\n'), E'\uFFFE', ''), NFD),
                    '[\u0300-\u036F]', '', 'g'), '{from}', '{to}')
                FROM "ResourceVersions" v
                LEFT JOIN "TestCaseDetails" d ON d."ResourceId" = v."ResourceId" AND d."VersionNumber" = v."Number";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_VersionSearchTexts_Text",
                table: "VersionSearchTexts",
                column: "Text")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A extensão fica: pode ter sido instalada antes, por outro uso do banco.
            migrationBuilder.DropTable(
                name: "VersionSearchTexts");
        }
    }
}
