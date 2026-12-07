using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CompanyRegulatorAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CompanyReportingSettings",
                columns: table => new
                {
                    SubscriberId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectorVersion = table.Column<int>(type: "integer", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyReportingSettings", x => new { x.SubscriberId, x.CompanyId });
                    table.ForeignKey(
                        name: "FK_CompanyReportingSettings_Companies_SubscriberId_CompanyId",
                        columns: x => new { x.SubscriberId, x.CompanyId },
                        principalTable: "Companies",
                        principalColumns: new[] { "SubscriberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyReportingSettings_RegulatoryConnectorVersion_Connect~",
                        column: x => x.ConnectorVersion,
                        principalTable: "RegulatoryConnectorVersion",
                        principalColumn: "Number",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompanyRegulatorGrants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscriberId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    BranchId = table.Column<Guid>(type: "uuid", nullable: true),
                    RdoCode = table.Column<string>(type: "text", nullable: true),
                    Categories = table.Column<string[]>(type: "text[]", nullable: false),
                    CanExport = table.Column<bool>(type: "boolean", nullable: false),
                    Reference = table.Column<string>(type: "text", nullable: false),
                    StartsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyRegulatorGrants", x => x.Id);
                    table.CheckConstraint("CK_RegulatorGrant_Period", " \"ExpiresAt\" > \"StartsAt\" ");
                    table.ForeignKey(
                        name: "FK_CompanyRegulatorGrants_Branches_SubscriberId_CompanyId_Bran~",
                        columns: x => new { x.SubscriberId, x.CompanyId, x.BranchId },
                        principalTable: "Branches",
                        principalColumns: new[] { "SubscriberId", "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyRegulatorGrants_Companies_SubscriberId_CompanyId",
                        columns: x => new { x.SubscriberId, x.CompanyId },
                        principalTable: "Companies",
                        principalColumns: new[] { "SubscriberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyRegulatorGrants_RdoReferences_RdoCode",
                        column: x => x.RdoCode,
                        principalTable: "RdoReferences",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyRegulatorGrants_TaxpayerProfiles_SubscriberId_CompanyId",
                        columns: x => new { x.SubscriberId, x.CompanyId },
                        principalTable: "TaxpayerProfiles",
                        principalColumns: new[] { "SubscriberId", "CompanyId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyRegulatorGrants_Users_CreatedBy",
                        column: x => x.CreatedBy,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyRegulatorGrants_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompanyRegulatorReadAudits",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    GrantId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscriberId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    BranchId = table.Column<Guid>(type: "uuid", nullable: true),
                    RdoCode = table.Column<string>(type: "text", nullable: true),
                    Category = table.Column<string>(type: "text", nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    Through = table.Column<DateOnly>(type: "date", nullable: false),
                    Page = table.Column<int>(type: "integer", nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false),
                    Export = table.Column<bool>(type: "boolean", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyRegulatorReadAudits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompanyRegulatorReadAudits_CompanyRegulatorGrants_GrantId",
                        column: x => x.GrantId,
                        principalTable: "CompanyRegulatorGrants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyReportingSettings_ConnectorVersion",
                table: "CompanyReportingSettings",
                column: "ConnectorVersion");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyRegulatorGrants_CreatedBy",
                table: "CompanyRegulatorGrants",
                column: "CreatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyRegulatorGrants_RdoCode",
                table: "CompanyRegulatorGrants",
                column: "RdoCode");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyRegulatorGrants_SubscriberId_CompanyId_BranchId",
                table: "CompanyRegulatorGrants",
                columns: new[] { "SubscriberId", "CompanyId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyRegulatorGrants_SubscriberId_CompanyId_CreatedAt",
                table: "CompanyRegulatorGrants",
                columns: new[] { "SubscriberId", "CompanyId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyRegulatorGrants_UserId_ExpiresAt",
                table: "CompanyRegulatorGrants",
                columns: new[] { "UserId", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyRegulatorReadAudits_GrantId",
                table: "CompanyRegulatorReadAudits",
                column: "GrantId");

            migrationBuilder.Sql("""
                CREATE FUNCTION efiscal_company_regulator_revoke_only() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'Regulator grants may only be revoked';
                    END IF;
                    IF OLD."RevokedAt" IS NOT NULL OR NEW."RevokedAt" IS NULL
                        OR (to_jsonb(NEW) - 'RevokedAt') <> (to_jsonb(OLD) - 'RevokedAt') THEN
                        RAISE EXCEPTION 'Regulator grants may only be revoked';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER company_regulator_grant_revoke_only BEFORE UPDATE OR DELETE ON "CompanyRegulatorGrants"
                    FOR EACH ROW EXECUTE FUNCTION efiscal_company_regulator_revoke_only();
                CREATE TRIGGER company_regulator_read_immutable BEFORE UPDATE OR DELETE ON "CompanyRegulatorReadAudits"
                    FOR EACH ROW EXECUTE FUNCTION efiscal_regulatory_immutable();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompanyReportingSettings");

            migrationBuilder.DropTable(
                name: "CompanyRegulatorReadAudits");

            migrationBuilder.DropTable(
                name: "CompanyRegulatorGrants");
            migrationBuilder.Sql("DROP FUNCTION efiscal_company_regulator_revoke_only();");
        }
    }
}
