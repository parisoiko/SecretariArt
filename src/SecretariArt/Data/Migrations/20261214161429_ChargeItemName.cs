using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecretariArt.Data.Migrations
{
    // Greek step 3 (plan, default 8): a charge billing makes is worded when shown, in the reader's language
    // (Models/ChargeText.cs), from its course's or bundle's name as billed (the new ItemName), its month, its classes and
    // their price. Until now billing stored the English words ("Acting I, December 2026", "Year 1 – Acting (bundle),
    // December 2026", "Contemporary, November 2026: 4 classes × €12.00").
    // The backfill takes a monthly or per-class charge's course name (a bundle charge's bundle name) only when the
    // stored words are exactly, letter case included, what billing wrote with that name, its month, its classes and
    // their price: then the charge reads the same in English as before, and its Description is emptied (it's for
    // one-off charges, as typed). A course or bundle renamed since, even only in case, or deleted, doesn't match: the
    // charge keeps its stored English and no ItemName, and shows that.
    /// <inheritdoc />
    public partial class ChargeItemName : Migration
    {
        // The English billing wrote before this step, as SQL, for the name given (a column): SQL Server's FORMAT gives
        // the British month name and amount; SQLite (ChargeItemNameTests) spells the months and uses printf.
        public static string English(bool sqlServer, string name)
        {
            string Join(params string[] parts) => sqlServer ? $"CONCAT({string.Join(", ", parts)})" : $"({string.Join(" || ", parts)})";
            string month = sqlServer
                ? "FORMAT(Charges.Month, 'MMMM yyyy', 'en-GB')"
                : "(CASE CAST(strftime('%m', Charges.Month) AS INTEGER) " +
                  string.Concat(new[] { "January", "February", "March", "April", "May", "June", "July", "August", "September",
                      "October", "November", "December" }.Select((m, i) => $"WHEN {i + 1} THEN '{m}' ")) +
                  "END || ' ' || strftime('%Y', Charges.Month))";
            string price = sqlServer
                ? "FORMAT(Charges.BaseAmount / Charges.Classes, 'N2', 'en-GB')"
                : "printf('%,.2f', CAST(Charges.BaseAmount AS REAL) / Charges.Classes)";
            string count = sqlServer ? "CAST(Charges.Classes AS nvarchar(10))" : "CAST(Charges.Classes AS TEXT)";
            string classes = "CASE WHEN Charges.Classes = 1 THEN ' class' ELSE ' classes' END";
            string times = sqlServer ? "N' × €'" : "' × €'";
            string perClass = Join("': '", count, classes, times, price);
            return Join(name,
                "CASE WHEN Charges.Kind = 'Bundle' THEN ' (bundle)' ELSE '' END",
                "', '", month,
                $"CASE WHEN Charges.Kind = 'PerClass' AND Charges.Classes > 0 THEN {perClass} ELSE '' END");
        }

        // Plain SQL for SQL Server and SQLite (ChargeItemNameTests runs the SQLite one). SQL Server compares case- and
        // accent-sensitively (its default collation would take "ballet" for "Ballet"); SQLite's = already does.
        public static string Backfill(bool sqlServer)
        {
            string Same(string name) => sqlServer
                ? $"Charges.Description COLLATE Latin1_General_CS_AS = {English(true, name)} COLLATE Latin1_General_CS_AS"
                : $"Charges.Description = {English(false, name)}";
            return $"""
                UPDATE Charges SET ItemName = (SELECT Courses.Name FROM Courses WHERE Courses.Id = Charges.CourseId)
                WHERE Kind IN ('Monthly', 'PerClass') AND Month IS NOT NULL AND ItemName IS NULL
                  AND EXISTS (SELECT 1 FROM Courses WHERE Courses.Id = Charges.CourseId AND {Same("Courses.Name")});
                UPDATE Charges SET ItemName = (SELECT Bundles.Name FROM Bundles WHERE Bundles.Id = Charges.BundleId)
                WHERE Kind = 'Bundle' AND Month IS NOT NULL AND ItemName IS NULL
                  AND EXISTS (SELECT 1 FROM Bundles WHERE Bundles.Id = Charges.BundleId AND {Same("Bundles.Name")});
                UPDATE Charges SET Description = '' WHERE ItemName IS NOT NULL AND Kind <> 'Other';
                """;
        }

        // Back to the stored English on the way down (a database before this step is only ever SQL Server).
        public static readonly string Restore = $"""
            UPDATE Charges SET Description = {English(true, "Charges.ItemName")}
            WHERE ItemName IS NOT NULL AND Month IS NOT NULL AND Kind <> 'Other';
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ItemName",
                table: "Charges",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.Sql(Backfill(migrationBuilder.ActiveProvider != "Microsoft.EntityFrameworkCore.Sqlite"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            if (migrationBuilder.ActiveProvider != "Microsoft.EntityFrameworkCore.Sqlite")
            {
                migrationBuilder.Sql(Restore);
            }

            migrationBuilder.DropColumn(
                name: "ItemName",
                table: "Charges");
        }
    }
}
