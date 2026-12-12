using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DevelopmentAnnualSubscriptionOffers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "PlanVersions",
                columns: new[] { "Id", "Active", "AllocationFrequency", "AnnualCredits", "AnnualPrice", "AutoTopUpAllowed", "Code", "CompanyLimit", "ConnectorCategories", "ConnectorLimit", "CreditValidityDays", "Description", "EffectiveAt", "Features", "GraceDays", "Integrations", "MonthlyCredits", "MonthlyPrice", "Name", "RenewalAllowed", "Rollover", "UserLimit", "Version" },
                values: new object[,]
                {
                    { new Guid("e415ca10-0000-4000-8000-000000000004"), true, "period", 5000, 0m, false, "free-demo", 3, new[] { "Accounting", "Commerce" }, 5, null, "Explore company setup and eFiscal invoicing for one year.", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), new[] { "Electronic invoice issuance and delivery", "Philippine tax configuration", "Secure invoice records and audit history", "Accounting field mapping", "Electronic invoice reconciliation", "BIR reporting readiness" }, 0, new[] { "autocount", "qbd", "qbo", "accountingsuite", "shopee" }, 0, 0m, "Free Demo", false, false, 10, 1 },
                    { new Guid("e415ca10-0000-4000-8000-000000000005"), true, "period", 5000, 1m, false, "peso-payment-test", 3, new[] { "Accounting", "Commerce" }, 5, null, "Test a one-time GCash or card checkout for a one-year subscription.", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), new[] { "Electronic invoice issuance and delivery", "Philippine tax configuration", "Secure invoice records and audit history", "Accounting field mapping", "Electronic invoice reconciliation", "BIR reporting readiness" }, 0, new[] { "autocount", "qbd", "qbo", "accountingsuite", "shopee" }, 0, 0m, "₱1 Payment Test", false, false, 10, 1 }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "PlanVersions",
                keyColumn: "Id",
                keyValue: new Guid("e415ca10-0000-4000-8000-000000000004"));

            migrationBuilder.DeleteData(
                table: "PlanVersions",
                keyColumn: "Id",
                keyValue: new Guid("e415ca10-0000-4000-8000-000000000005"));
        }
    }
}
