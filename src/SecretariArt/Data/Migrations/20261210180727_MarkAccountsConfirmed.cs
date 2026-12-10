using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecretariArt.Data.Migrations
{
    // Email notifications step 9 (owner, Q5 A): from now on an address is confirmed before its account can sign in.
    // Every account made before this step is marked confirmed, so nobody already using the app is locked out (there are
    // no real users yet; the demo and QA accounts are seeded confirmed anyway). No change to the tables.
    /// <inheritdoc />
    public partial class MarkAccountsConfirmed : Migration
    {
        // Plain SQL that SQL Server and SQLite both read (MarkAccountsConfirmedTests runs it on SQLite).
        public const string Sql = "UPDATE AspNetUsers SET EmailConfirmed = 1 WHERE EmailConfirmed = 0;";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: which accounts weren't confirmed before isn't known any more, and leaving them confirmed
            // is what the app before this step expected anyway (it never looked).
        }
    }
}
