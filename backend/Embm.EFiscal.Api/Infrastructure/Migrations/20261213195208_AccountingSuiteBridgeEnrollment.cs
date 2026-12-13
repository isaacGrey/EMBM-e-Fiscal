using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AccountingSuiteBridgeEnrollment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "BoundAt",
                table: "DesktopAgentRegistrations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BoundResourceId",
                table: "DesktopAgentRegistrations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BoundSchema",
                table: "DesktopAgentRegistrations",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "EnrolledPublicKey",
                table: "DesktopAgentRegistrations",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "LastSequence",
                table: "DesktopAgentRegistrations",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<Guid>(
                name: "ObservedResourceId",
                table: "DesktopAgentRegistrations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ObservedSchema",
                table: "DesktopAgentRegistrations",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BoundAt",
                table: "DesktopAgentRegistrations");

            migrationBuilder.DropColumn(
                name: "BoundResourceId",
                table: "DesktopAgentRegistrations");

            migrationBuilder.DropColumn(
                name: "BoundSchema",
                table: "DesktopAgentRegistrations");

            migrationBuilder.DropColumn(
                name: "EnrolledPublicKey",
                table: "DesktopAgentRegistrations");

            migrationBuilder.DropColumn(
                name: "LastSequence",
                table: "DesktopAgentRegistrations");

            migrationBuilder.DropColumn(
                name: "ObservedResourceId",
                table: "DesktopAgentRegistrations");

            migrationBuilder.DropColumn(
                name: "ObservedSchema",
                table: "DesktopAgentRegistrations");
        }
    }
}
