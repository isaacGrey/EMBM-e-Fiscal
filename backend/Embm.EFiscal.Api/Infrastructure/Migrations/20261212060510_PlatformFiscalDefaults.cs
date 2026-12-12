using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PlatformFiscalDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FiscalDefaultsVersions",
                columns: table => new
                {
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    ChoiceIds = table.Column<string[]>(type: "text[]", nullable: false),
                    InvoicePaper = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                    InvoiceVersion = table.Column<int>(type: "integer", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PublishedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalDefaultsVersions", x => x.Revision);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FiscalDefaultsVersions");
        }
    }
}
