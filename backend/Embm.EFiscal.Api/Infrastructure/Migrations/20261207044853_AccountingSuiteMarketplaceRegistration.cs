using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AccountingSuiteMarketplaceRegistration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "UX_AccountingSuiteBridge_ActiveKey",
                table: "DesktopAgentRegistrations",
                column: "PublicKeyFingerprint",
                unique: true,
                filter: "\"RevokedAt\" IS NULL AND \"InstalledAdapters\" @> '[{\"code\":\"accountingsuite\"}]'::jsonb");

            migrationBuilder.CreateIndex(
                name: "UX_AccountingSuiteBridge_ActiveSubscriber",
                table: "DesktopAgentRegistrations",
                column: "SubscriberId",
                unique: true,
                filter: "\"RevokedAt\" IS NULL AND \"InstalledAdapters\" @> '[{\"code\":\"accountingsuite\"}]'::jsonb");

            migrationBuilder.Sql("""
                INSERT INTO "ConnectorVersions" ("Id", "ConnectorId", "Number", "Revision", "State", "Adapter", "Category",
                    "Availability", "Configuration", "CreatedAt", "PublishedAt")
                SELECT 'f15ca107-0000-4000-8002-000000000007', connector."Id", 2, 1, 'Published', 'review-only',
                    'Accounting Software', 'Planned',
                    '{
                        "name": "AccountingSuite / 1C",
                        "description": "Prepare committed eFiscal sales documents for your company’s AccountingSuite database.",
                        "deployment": "Desktop Agent Adapter",
                        "apiVersion": "",
                        "editions": [],
                        "regions": [],
                        "documentation": ["https://1c-dn.com/1c_enterprise/rest_interface/"],
                        "requirements": ["The eFiscal Account Owner registers one Windows bridge per subscriber.", "The bridge must verify the approved infobase for the selected Company File."],
                        "authentication": ["Desktop Agent Authorization"],
                        "priority": "Planned",
                        "logoLabel": "1C",
                        "capabilities": [
                            {"code": "SalesOrderCreate", "verification": "Proposed"},
                            {"code": "SalesInvoiceCreate", "verification": "Proposed"},
                            {"code": "CreditMemoCreate", "verification": "Proposed"}
                        ],
                        "origins": [],
                        "manualOperations": []
                    }'::jsonb,
                    '2026-12-07T04:48:53Z', '2026-12-07T04:48:53Z'
                FROM "Connectors" connector
                WHERE connector."Code" = 'accountingsuite'
                  AND NOT EXISTS (SELECT 1 FROM "ConnectorVersions" version
                      WHERE version."ConnectorId" = connector."Id" AND version."Number" >= 2);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM "ConnectorVersions" WHERE "Id" = 'f15ca107-0000-4000-8002-000000000007';
                """);

            migrationBuilder.DropIndex(
                name: "UX_AccountingSuiteBridge_ActiveKey",
                table: "DesktopAgentRegistrations");

            migrationBuilder.DropIndex(
                name: "UX_AccountingSuiteBridge_ActiveSubscriber",
                table: "DesktopAgentRegistrations");
        }
    }
}
