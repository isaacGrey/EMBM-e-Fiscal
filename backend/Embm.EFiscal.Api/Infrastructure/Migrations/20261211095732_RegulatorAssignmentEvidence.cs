using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RegulatorAssignmentEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_CompanyRegulatorGrants_SubscriberId_CompanyId_Id",
                table: "CompanyRegulatorGrants",
                columns: new[] { "SubscriberId", "CompanyId", "Id" });

            migrationBuilder.CreateTable(
                name: "CompanyRegulatorGrantEvidence",
                columns: table => new
                {
                    SubscriberId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    GrantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Filename = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyRegulatorGrantEvidence", x => new { x.SubscriberId, x.CompanyId, x.GrantId });
                    table.CheckConstraint("CK_RegulatorGrantEvidence_Size", " octet_length(\"Content\") BETWEEN 1 AND 2097152 ");
                    table.ForeignKey(
                        name: "FK_CompanyRegulatorGrantEvidence_CompanyRegulatorGrants_Subscr~",
                        columns: x => new { x.SubscriberId, x.CompanyId, x.GrantId },
                        principalTable: "CompanyRegulatorGrants",
                        principalColumns: new[] { "SubscriberId", "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                CREATE TRIGGER company_regulator_grant_evidence_immutable
                    BEFORE UPDATE OR DELETE ON "CompanyRegulatorGrantEvidence"
                    FOR EACH ROW EXECUTE FUNCTION efiscal_regulatory_immutable();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompanyRegulatorGrantEvidence");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_CompanyRegulatorGrants_SubscriberId_CompanyId_Id",
                table: "CompanyRegulatorGrants");
        }
    }
}
