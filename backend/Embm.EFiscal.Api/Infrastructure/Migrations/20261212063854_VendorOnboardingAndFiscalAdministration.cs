using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class VendorOnboardingAndFiscalAdministration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomChoicesJson",
                table: "FiscalDefaultsVersions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoiceStyleJson",
                table: "FiscalDefaultsVersions",
                type: "text",
                nullable: true);

            migrationBuilder.InsertData(
                table: "PermissionDefinitions",
                column: "Id",
                values: new object[]
                {
                    "Accounts.Import",
                    "Accounts.Manage",
                    "Accounts.View"
                });

            migrationBuilder.InsertData(
                table: "Roles",
                columns: new[] { "Id", "Name" },
                values: new object[] { "client-operator", "Client Operator" });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionId", "RoleId" },
                values: new object[,]
                {
                    { "Accounts.Import", "accountant" },
                    { "Accounts.Manage", "accountant" },
                    { "Accounts.View", "accountant" },
                    { "Accounts.View", "auditor" },
                    { "Accounts.Import", "client-operator" },
                    { "Accounts.View", "client-operator" },
                    { "Branch.View", "client-operator" },
                    { "Company.View", "client-operator" },
                    { "CreditMemo.SaveAndSend", "client-operator" },
                    { "CreditMemo.View", "client-operator" },
                    { "Customers.Import", "client-operator" },
                    { "Customers.View", "client-operator" },
                    { "DiscountGroups.View", "client-operator" },
                    { "Invoice.Create", "client-operator" },
                    { "Invoice.SaveAndSend", "client-operator" },
                    { "Invoice.View", "client-operator" },
                    { "Items.View", "client-operator" },
                    { "MasterData.Calculate", "client-operator" },
                    { "MasterData.View", "client-operator" },
                    { "PriceLists.View", "client-operator" },
                    { "SalesOrder.Save", "client-operator" },
                    { "SalesOrder.View", "client-operator" },
                    { "TaxGroups.View", "client-operator" },
                    { "Accounts.Import", "company-admin" },
                    { "Accounts.Manage", "company-admin" },
                    { "Accounts.View", "company-admin" },
                    { "Accounts.View", "encoder" },
                    { "Accounts.Import", "owner" },
                    { "Accounts.Manage", "owner" },
                    { "Accounts.View", "owner" },
                    { "Accounts.View", "readonly" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.Import", "accountant" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.Manage", "accountant" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.View", "accountant" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.View", "auditor" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.Import", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Branch.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Company.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "CreditMemo.SaveAndSend", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "CreditMemo.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Customers.Import", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Customers.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "DiscountGroups.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Invoice.Create", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Invoice.SaveAndSend", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Invoice.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Items.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "MasterData.Calculate", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "MasterData.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "PriceLists.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "SalesOrder.Save", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "SalesOrder.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "TaxGroups.View", "client-operator" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.Import", "company-admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.Manage", "company-admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.View", "company-admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.View", "encoder" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.Import", "owner" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.Manage", "owner" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.View", "owner" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { "Accounts.View", "readonly" });

            migrationBuilder.DeleteData(
                table: "PermissionDefinitions",
                keyColumn: "Id",
                keyValue: "Accounts.Import");

            migrationBuilder.DeleteData(
                table: "PermissionDefinitions",
                keyColumn: "Id",
                keyValue: "Accounts.Manage");

            migrationBuilder.DeleteData(
                table: "PermissionDefinitions",
                keyColumn: "Id",
                keyValue: "Accounts.View");

            migrationBuilder.DeleteData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: "client-operator");

            migrationBuilder.DropColumn(
                name: "CustomChoicesJson",
                table: "FiscalDefaultsVersions");

            migrationBuilder.DropColumn(
                name: "InvoiceStyleJson",
                table: "FiscalDefaultsVersions");
        }
    }
}
