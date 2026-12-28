using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecretariArt.Data.Migrations
{
    // Membership history and clean-up, step 1: when each account was made, and when an account email last carried a link
    // to it, for the nightly clean-up of never-confirmed accounts (step 2). No creation time was ever kept before, so an
    // account still waiting to be confirmed gets the moment this runs (owner, 28 Dec: the install clean-up deletes nothing
    // the first time; such accounts go 14 days later, in the nightly check). Confirmed accounts keep it empty ("from
    // before it was recorded"): nothing reads it for them.
    /// <inheritdoc />
    public partial class AccountCreatedAndLinkTimes : Migration
    {
        // `now`: SQL Server's SYSUTCDATETIME() here (UTC, the moment the migration runs, as TimeProvider stamps them);
        // AccountCreatedAndLinkTimesTests runs it on SQLite with a fixed time.
        public static string Sql(string now) =>
            $"UPDATE AspNetUsers SET CreatedAt = {now} WHERE EmailConfirmed = 0 AND CreatedAt IS NULL;";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "AspNetUsers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastAccountLinkAt",
                table: "AspNetUsers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.Sql(Sql("SYSUTCDATETIME()"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LastAccountLinkAt",
                table: "AspNetUsers");
        }
    }
}
