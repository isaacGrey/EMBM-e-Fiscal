using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AccountingSuiteInvoiceExecution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BridgeDraftKey",
                table: "SyncOperations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<JsonElement>(
                name: "BridgeObservation",
                table: "SyncOperations",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BridgeRegistrationId",
                table: "SyncOperations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BridgeWriteStage",
                table: "SyncOperations",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<JsonElement>(
                name: "ObservedInvoiceReferences",
                table: "DesktopAgentRegistrations",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_DesktopAgentRegistrations_SubscriberId_CompanyId_Id",
                table: "DesktopAgentRegistrations",
                columns: new[] { "SubscriberId", "CompanyId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_SyncOperations_SubscriberId_CompanyId_BridgeRegistrationId",
                table: "SyncOperations",
                columns: new[] { "SubscriberId", "CompanyId", "BridgeRegistrationId" });

            migrationBuilder.AddForeignKey(
                name: "FK_SyncOperations_DesktopAgentRegistrations_SubscriberId_Compa~",
                table: "SyncOperations",
                columns: new[] { "SubscriberId", "CompanyId", "BridgeRegistrationId" },
                principalTable: "DesktopAgentRegistrations",
                principalColumns: new[] { "SubscriberId", "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SyncOperations_DesktopAgentRegistrations_SubscriberId_Compa~",
                table: "SyncOperations");

            migrationBuilder.DropIndex(
                name: "IX_SyncOperations_SubscriberId_CompanyId_BridgeRegistrationId",
                table: "SyncOperations");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_DesktopAgentRegistrations_SubscriberId_CompanyId_Id",
                table: "DesktopAgentRegistrations");

            migrationBuilder.DropColumn(
                name: "BridgeDraftKey",
                table: "SyncOperations");

            migrationBuilder.DropColumn(
                name: "BridgeObservation",
                table: "SyncOperations");

            migrationBuilder.DropColumn(
                name: "BridgeRegistrationId",
                table: "SyncOperations");

            migrationBuilder.DropColumn(
                name: "BridgeWriteStage",
                table: "SyncOperations");

            migrationBuilder.DropColumn(
                name: "ObservedInvoiceReferences",
                table: "DesktopAgentRegistrations");
        }
    }
}
