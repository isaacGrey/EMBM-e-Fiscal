using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ManualPayAsYouGo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Documents_Action",
                table: "FiscalDocuments");

            migrationBuilder.AddColumn<Guid>(
                name: "ManualBillingTermId",
                table: "FiscalDocuments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ManualBillingTerms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscriberId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    InvoiceRate = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    EffectiveAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ManualBillingTerms", x => x.Id);
                    table.UniqueConstraint("AK_ManualBillingTerms_SubscriberId_Id", x => new { x.SubscriberId, x.Id });
                    table.CheckConstraint("CK_ManualBillingTerms", "\"Revision\" > 0 AND (\"InvoiceRate\" IS NULL OR \"InvoiceRate\" > 0)");
                    table.ForeignKey(
                        name: "FK_ManualBillingTerms_Subscribers_SubscriberId",
                        column: x => x.SubscriberId,
                        principalTable: "Subscribers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FiscalDocuments_SubscriberId_CommittedAt",
                table: "FiscalDocuments",
                columns: new[] { "SubscriberId", "CommittedAt" },
                filter: "\"ManualBillingTermId\" IS NOT NULL AND \"Type\" = 'SalesInvoice'");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalDocuments_SubscriberId_ManualBillingTermId",
                table: "FiscalDocuments",
                columns: new[] { "SubscriberId", "ManualBillingTermId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Documents_Action",
                table: "FiscalDocuments",
                sql: "(\"Credits\" = CASE WHEN \"Type\" = 'SalesOrder' OR \"ManualBillingTermId\" IS NOT NULL THEN 0 ELSE 1 END) AND\r\n((\"Type\" = 'SalesOrder' AND \"ManualBillingTermId\" IS NULL AND \"SourceDocumentId\" IS NULL AND \"ExternalOrderKey\" IS NULL AND \"HistoricalInvoiceReferenceId\" IS NULL) OR\r\n(\"Type\" = 'SalesInvoice' AND \"HistoricalInvoiceReferenceId\" IS NULL AND (\"SourceDocumentId\" IS NULL OR \"ExternalOrderKey\" IS NULL)) OR\r\n(\"Type\" = 'CreditMemo' AND \"ExternalOrderKey\" IS NULL AND\r\n  ((\"SourceDocumentId\" IS NOT NULL AND \"HistoricalInvoiceReferenceId\" IS NULL) OR\r\n   (\"DevelopmentFixture\" AND \"SourceDocumentId\" IS NULL AND \"HistoricalInvoiceReferenceId\" IS NOT NULL))))");

            migrationBuilder.CreateIndex(
                name: "IX_ManualBillingTerms_SubscriberId_Revision",
                table: "ManualBillingTerms",
                columns: new[] { "SubscriberId", "Revision" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_FiscalDocuments_ManualBillingTerms_SubscriberId_ManualBilli~",
                table: "FiscalDocuments",
                columns: new[] { "SubscriberId", "ManualBillingTermId" },
                principalTable: "ManualBillingTerms",
                principalColumns: new[] { "SubscriberId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                CREATE TRIGGER manual_billing_term_immutable
                    BEFORE UPDATE OR DELETE ON "ManualBillingTerms"
                    FOR EACH ROW EXECUTE FUNCTION efiscal_regulatory_immutable();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "ManualBillingTerms") THEN
                        RAISE EXCEPTION 'Published manual billing terms must be preserved';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_FiscalDocuments_ManualBillingTerms_SubscriberId_ManualBilli~",
                table: "FiscalDocuments");

            migrationBuilder.DropTable(
                name: "ManualBillingTerms");

            migrationBuilder.DropIndex(
                name: "IX_FiscalDocuments_SubscriberId_CommittedAt",
                table: "FiscalDocuments");

            migrationBuilder.DropIndex(
                name: "IX_FiscalDocuments_SubscriberId_ManualBillingTermId",
                table: "FiscalDocuments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Documents_Action",
                table: "FiscalDocuments");

            migrationBuilder.DropColumn(
                name: "ManualBillingTermId",
                table: "FiscalDocuments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Documents_Action",
                table: "FiscalDocuments",
                sql: "(\"Type\" = 'SalesOrder' AND \"Credits\" = 0 AND \"SourceDocumentId\" IS NULL AND \"ExternalOrderKey\" IS NULL AND \"HistoricalInvoiceReferenceId\" IS NULL) OR\n(\"Type\" = 'SalesInvoice' AND \"Credits\" = 1 AND \"HistoricalInvoiceReferenceId\" IS NULL AND (\"SourceDocumentId\" IS NULL OR \"ExternalOrderKey\" IS NULL)) OR\n(\"Type\" = 'CreditMemo' AND \"Credits\" = 1 AND \"ExternalOrderKey\" IS NULL AND\n  ((\"SourceDocumentId\" IS NOT NULL AND \"HistoricalInvoiceReferenceId\" IS NULL) OR\n   (\"DevelopmentFixture\" AND \"SourceDocumentId\" IS NULL AND \"HistoricalInvoiceReferenceId\" IS NOT NULL)))");
        }
    }
}
