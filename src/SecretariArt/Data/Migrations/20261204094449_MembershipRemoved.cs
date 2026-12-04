using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecretariArt.Data.Migrations
{
    /// <inheritdoc />
    public partial class MembershipRemoved : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RemovedAt",
                table: "Memberships",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RemovedById",
                table: "Memberships",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_RemovedById",
                table: "Memberships",
                column: "RemovedById");

            migrationBuilder.AddForeignKey(
                name: "FK_Memberships_AspNetUsers_RemovedById",
                table: "Memberships",
                column: "RemovedById",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Memberships_AspNetUsers_RemovedById",
                table: "Memberships");

            migrationBuilder.DropIndex(
                name: "IX_Memberships_RemovedById",
                table: "Memberships");

            migrationBuilder.DropColumn(
                name: "RemovedAt",
                table: "Memberships");

            migrationBuilder.DropColumn(
                name: "RemovedById",
                table: "Memberships");
        }
    }
}
