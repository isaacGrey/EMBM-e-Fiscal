using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class VerifiedClientOnboarding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "JobTitle",
                table: "SubscriberMemberships",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OfficePhone",
                table: "SubscriberMemberships",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ActivationDigest",
                table: "Invitations",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ActivationFailures",
                table: "Invitations",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EmailConfirmationExpiresAt",
                table: "ConnectionRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmailConfirmationFailures",
                table: "ConnectionRequests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "EmailConfirmationHash",
                table: "ConnectionRequests",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EmailConfirmedAt",
                table: "ConnectionRequests",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "JobTitle",
                table: "SubscriberMemberships");

            migrationBuilder.DropColumn(
                name: "OfficePhone",
                table: "SubscriberMemberships");

            migrationBuilder.DropColumn(
                name: "ActivationDigest",
                table: "Invitations");

            migrationBuilder.DropColumn(
                name: "ActivationFailures",
                table: "Invitations");

            migrationBuilder.DropColumn(
                name: "EmailConfirmationExpiresAt",
                table: "ConnectionRequests");

            migrationBuilder.DropColumn(
                name: "EmailConfirmationFailures",
                table: "ConnectionRequests");

            migrationBuilder.DropColumn(
                name: "EmailConfirmationHash",
                table: "ConnectionRequests");

            migrationBuilder.DropColumn(
                name: "EmailConfirmedAt",
                table: "ConnectionRequests");
        }
    }
}
