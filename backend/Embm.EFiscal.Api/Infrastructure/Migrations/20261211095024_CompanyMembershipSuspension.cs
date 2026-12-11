using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CompanyMembershipSuspension : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                table: "SecurityAudits",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SuspendedAt",
                table: "CompanyMemberships",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "CompanyMemberships" WHERE "SuspendedAt" IS NOT NULL) THEN
                        RAISE EXCEPTION 'This downgrade would restore suspended company access.';
                    END IF;
                END;
                $$;
                """);

            migrationBuilder.DropColumn(
                name: "CompanyId",
                table: "SecurityAudits");

            migrationBuilder.DropColumn(
                name: "SuspendedAt",
                table: "CompanyMemberships");
        }
    }
}
