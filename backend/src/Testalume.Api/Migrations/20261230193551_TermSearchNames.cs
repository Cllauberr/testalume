using System.Linq;
using System.Text;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Testalume.Migrations
{
    /// <inheritdoc />
    public partial class TermSearchNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SearchName",
                table: "TaxonomyTerms",
                type: "text",
                nullable: true);

            // O resultado de lower() depende do sistema e do idioma do banco; esta tabela é a da API.
            var upper = Enumerable.Range(0, 0x110000).Where(Rune.IsValid).Select(code => new Rune(code))
                .Where(rune => Rune.ToLowerInvariant(rune) != rune).ToList();
            var from = string.Concat(upper);
            var to = string.Concat(upper.Select(Rune.ToLowerInvariant));

            // Mesma regra com que a API normaliza o nome.
            migrationBuilder.Sql($"""
                UPDATE "TaxonomyTerms"
                SET "SearchName" = translate(regexp_replace(normalize("Name", NFD), '[\u0300-\u036F]', '', 'g'), '{from}', '{to}');
                """);

            migrationBuilder.AlterColumn<string>(
                name: "SearchName",
                table: "TaxonomyTerms",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SearchName",
                table: "TaxonomyTerms");
        }
    }
}
