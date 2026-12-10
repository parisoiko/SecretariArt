using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecretariArt.Data.Migrations
{
    /// <inheritdoc />
    public partial class EmailGrouping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Content",
                table: "OutgoingEmails",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Grouped",
                table: "OutgoingEmails",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MergedIntoId",
                table: "OutgoingEmails",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutgoingEmails_MergedIntoId",
                table: "OutgoingEmails",
                column: "MergedIntoId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OutgoingEmails_MergedIntoId",
                table: "OutgoingEmails");

            migrationBuilder.DropColumn(
                name: "Content",
                table: "OutgoingEmails");

            migrationBuilder.DropColumn(
                name: "Grouped",
                table: "OutgoingEmails");

            migrationBuilder.DropColumn(
                name: "MergedIntoId",
                table: "OutgoingEmails");
        }
    }
}
