using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProductionVendorMfa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "VendorMfaLastStep",
                table: "UserIdentities",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VendorMfaSecret",
                table: "UserIdentities",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VendorMfaLastStep",
                table: "UserIdentities");

            migrationBuilder.DropColumn(
                name: "VendorMfaSecret",
                table: "UserIdentities");
        }
    }
}
