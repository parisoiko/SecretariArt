using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecretariArt.Data.Migrations
{
    // Greek step 5 (plan, default 9): why a draft couldn't place a group's classes is stored as a phrase (a key of
    // ScheduleText and its facts, as JSON: Models/Phrase) in the new Wording, and worded when the draft is shown, in the
    // reader's language. Until now the generator stored English sentences in Reason.
    // The backfill converts the two reasons that are always the same words (no names, times or counts in them); a reason
    // with facts in it ("No time works: … For example: …") can't be read back reliably, so it keeps its English, and the
    // draft page shows it marked lang="en". A draft is replaced on the next Generate anyway.
    /// <inheritdoc />
    public partial class DraftGapWording : Migration
    {
        // The fixed reasons, as the generator wrote them, and their phrases as Phrase.ToJson writes them
        // (DraftGapWordingTests checks both against the code).
        public static readonly (string English, string Json)[] Fixed =
        [
            ("The generator ran out of time before finding a timetable. Try again, or place a few classes by hand first.",
             """{"Key":"Gap.OutOfTime","Args":[]}"""),
            ("There are no classrooms yet (see Classrooms).", """{"Key":"Gap.NoRooms","Args":[]}"""),
        ];

        // What a newer reason says on the way down, when it isn't one of the fixed ones: the words can't be made in SQL.
        public const string Unreadable = "Generate the draft again to see why.";

        private static string Quote(string text) => "N'" + text.Replace("'", "''") + "'";

        // Plain SQL for SQL Server and SQLite (DraftGapWordingTests runs the SQLite one). SQL Server compares case- and
        // accent-sensitively here; SQLite's = already does.
        public static string Backfill(bool sqlServer) => string.Concat(Fixed.Select(f =>
            $"UPDATE DraftGaps SET Wording = {Text(f.Json, sqlServer)}, Reason = '' " +
            $"WHERE Wording IS NULL AND Reason{(sqlServer ? " COLLATE Latin1_General_CS_AS" : "")} = {Text(f.English, sqlServer)};\n"));

        // Back to the stored English on the way down, before the column goes (SQL Server; DraftGapWordingTests runs the
        // SQLite one for the round trip).
        public static string Restore(bool sqlServer) =>
            string.Concat(Fixed.Select(f => $"UPDATE DraftGaps SET Reason = {Text(f.English, sqlServer)} WHERE Wording = {Text(f.Json, sqlServer)};\n")) +
            $"UPDATE DraftGaps SET Reason = {Text(Unreadable, sqlServer)} WHERE Wording IS NOT NULL AND Reason = '';\n";

        private static string Text(string text, bool sqlServer) => sqlServer ? Quote(text) : "'" + text.Replace("'", "''") + "'";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Wording",
                table: "DraftGaps",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.Sql(Backfill(migrationBuilder.ActiveProvider != "Microsoft.EntityFrameworkCore.Sqlite"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            if (migrationBuilder.ActiveProvider != "Microsoft.EntityFrameworkCore.Sqlite")
            {
                migrationBuilder.Sql(Restore(sqlServer: true));
            }

            migrationBuilder.DropColumn(
                name: "Wording",
                table: "DraftGaps");
        }
    }
}
