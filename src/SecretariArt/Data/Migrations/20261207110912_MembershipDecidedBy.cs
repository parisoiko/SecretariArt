using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecretariArt.Data.Migrations
{
    /// <inheritdoc />
    public partial class MembershipDecidedBy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DecidedById",
                table: "Memberships",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_DecidedById",
                table: "Memberships",
                column: "DecidedById");

            migrationBuilder.AddForeignKey(
                name: "FK_Memberships_AspNetUsers_DecidedById",
                table: "Memberships",
                column: "DecidedById",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Memberships_AspNetUsers_DecidedById",
                table: "Memberships");

            migrationBuilder.DropIndex(
                name: "IX_Memberships_DecidedById",
                table: "Memberships");

            migrationBuilder.DropColumn(
                name: "DecidedById",
                table: "Memberships");
        }
    }
}
