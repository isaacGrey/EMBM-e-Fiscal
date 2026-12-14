using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BranchInvoiceAuthorization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "InvoicePermitVersions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Ocn",
                table: "InvoicePermitVersions",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePermitVersions_SubscriberId_CompanyId_BranchId",
                table: "InvoicePermitVersions",
                columns: new[] { "SubscriberId", "CompanyId", "BranchId" });

            migrationBuilder.AddForeignKey(
                name: "FK_InvoicePermitVersions_Branches_SubscriberId_CompanyId_Branc~",
                table: "InvoicePermitVersions",
                columns: new[] { "SubscriberId", "CompanyId", "BranchId" },
                principalTable: "Branches",
                principalColumns: new[] { "SubscriberId", "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InvoicePermitVersions_Branches_SubscriberId_CompanyId_Branc~",
                table: "InvoicePermitVersions");

            migrationBuilder.DropIndex(
                name: "IX_InvoicePermitVersions_SubscriberId_CompanyId_BranchId",
                table: "InvoicePermitVersions");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "InvoicePermitVersions");

            migrationBuilder.DropColumn(
                name: "Ocn",
                table: "InvoicePermitVersions");
        }
    }
}
