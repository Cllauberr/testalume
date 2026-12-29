using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api_rest.Migrations.Testalume
{
    /// <inheritdoc />
    public partial class TotpLastUsedStep : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "LastTotpStep",
                table: "AspNetUsers",
                type: "bigint",
                nullable: true);

            // O registro antigo não diz a qual intervalo o código pertencia; assume o mais novo possível
            // (dois à frente) para que nenhum código já usado volte a valer.
            migrationBuilder.Sql("""
                UPDATE "AspNetUsers"
                SET "LastTotpStep" = floor(extract(epoch FROM "LastTotpAt") / 30)::bigint + 2
                WHERE "LastTotpAt" IS NOT NULL;
                """);

            migrationBuilder.DropColumn(
                name: "LastTotpAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LastTotpHash",
                table: "AspNetUsers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastTotpStep",
                table: "AspNetUsers");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastTotpAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastTotpHash",
                table: "AspNetUsers",
                type: "text",
                nullable: true);
        }
    }
}
