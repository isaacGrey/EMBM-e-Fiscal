using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RegulatorRestrictionsAndCompanyAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "SecurityAudits",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Endpoint",
                table: "SecurityAudits",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Method",
                table: "SecurityAudits",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StatusCode",
                table: "SecurityAudits",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "BusinessDate",
                table: "SecurityAudits",
                type: "date",
                nullable: false,
                computedColumnSql: "(\"At\" AT TIME ZONE 'Asia/Manila')::date",
                stored: true);

            migrationBuilder.CreateTable(
                name: "RegulatorRestrictions",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RdoCode = table.Column<string>(type: "text", nullable: true),
                    SubscriberId = table.Column<Guid>(type: "uuid", nullable: true),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegulatorRestrictions", x => x.UserId);
                    table.CheckConstraint("CK_RegulatorRestriction_Scope", "(\"RdoCode\" IS NOT NULL AND \"SubscriberId\" IS NULL AND \"CompanyId\" IS NULL) OR\r\n(\"RdoCode\" IS NULL AND \"SubscriberId\" IS NOT NULL AND \"CompanyId\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_RegulatorRestrictions_Companies_SubscriberId_CompanyId",
                        columns: x => new { x.SubscriberId, x.CompanyId },
                        principalTable: "Companies",
                        principalColumns: new[] { "SubscriberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RegulatorRestrictions_RdoReferences_RdoCode",
                        column: x => x.RdoCode,
                        principalTable: "RdoReferences",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RegulatorRestrictions_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityAudits_SubscriberId_CompanyId_At",
                table: "SecurityAudits",
                columns: new[] { "SubscriberId", "CompanyId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_RegulatorRestrictions_RdoCode",
                table: "RegulatorRestrictions",
                column: "RdoCode");

            migrationBuilder.CreateIndex(
                name: "IX_RegulatorRestrictions_SubscriberId_CompanyId",
                table: "RegulatorRestrictions",
                columns: new[] { "SubscriberId", "CompanyId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RegulatorRestrictions");

            migrationBuilder.DropIndex(
                name: "IX_SecurityAudits_SubscriberId_CompanyId_At",
                table: "SecurityAudits");

            migrationBuilder.DropColumn(
                name: "BusinessDate",
                table: "SecurityAudits");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "SecurityAudits");

            migrationBuilder.DropColumn(
                name: "Endpoint",
                table: "SecurityAudits");

            migrationBuilder.DropColumn(
                name: "Method",
                table: "SecurityAudits");

            migrationBuilder.DropColumn(
                name: "StatusCode",
                table: "SecurityAudits");
        }
    }
}
