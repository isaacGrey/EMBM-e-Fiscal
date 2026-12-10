using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Embm.EFiscal.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class VendorCompanyInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "InvitedById",
                table: "Invitations",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "VendorInvitedById",
                table: "Invitations",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_VendorInvitedById",
                table: "Invitations",
                column: "VendorInvitedById");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Invitations_OneInviter",
                table: "Invitations",
                sql: "(\"InvitedById\" IS NULL) <> (\"VendorInvitedById\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_Invitations_Subscribers_SubscriberId",
                table: "Invitations",
                column: "SubscriberId",
                principalTable: "Subscribers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Invitations_Users_VendorInvitedById",
                table: "Invitations",
                column: "VendorInvitedById",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM "Invitations" WHERE "VendorInvitedById" IS NOT NULL;""");

            migrationBuilder.DropForeignKey(
                name: "FK_Invitations_Subscribers_SubscriberId",
                table: "Invitations");

            migrationBuilder.DropForeignKey(
                name: "FK_Invitations_Users_VendorInvitedById",
                table: "Invitations");

            migrationBuilder.DropIndex(
                name: "IX_Invitations_VendorInvitedById",
                table: "Invitations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Invitations_OneInviter",
                table: "Invitations");

            migrationBuilder.DropColumn(
                name: "VendorInvitedById",
                table: "Invitations");

            migrationBuilder.AlterColumn<Guid>(
                name: "InvitedById",
                table: "Invitations",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
