using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Testalume.Migrations
{
    /// <inheritdoc />
    public partial class CategoryRevision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "Revision",
                table: "TaxonomyCategories",
                type: "uuid",
                nullable: false,
                defaultValueSql: "gen_random_uuid()");

            // O padrão só preenche as linhas existentes; daqui em diante o valor vem da API.
            migrationBuilder.AlterColumn<Guid>(
                name: "Revision",
                table: "TaxonomyCategories",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldDefaultValueSql: "gen_random_uuid()");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Revision",
                table: "TaxonomyCategories");
        }
    }
}
