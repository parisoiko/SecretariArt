using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecretariArt.Data.Migrations
{
    // Membership history and clean-up, step 2: the one-off clean-up at install (owner, 28 Dec, Q2). Deletes, once, every
    // account whose address was never confirmed, made more than 14 days before this runs, sent no account link in the
    // last 2 days, and holding nothing: the same conditions as the nightly UnconfirmedAccountCleanup, which takes over
    // from here (AccountCleanupTests runs this SQL on SQLite and checks it deletes exactly what the code would).
    // - A plain "CreatedAt < cutoff": an empty CreatedAt (a confirmed account from before step 1) never matches.
    //   Unconfirmed accounts from before step 1 got the moment step 1's migration ran, so none goes on a guess.
    // - A confirmed account is never deleted.
    // - The database takes with each account every row that cascades from it (ON DELETE CASCADE): Identity's claims,
    //   logins, tokens and roles (a role keeps the account, so never in practice), memberships (likewise),
    //   notifications, outgoing emails, email preferences, the calendar link and teaching availability (normally none
    //   exist).
    // Nothing to undo in Down: deleted accounts held nothing, and their people can simply register again.
    /// <inheritdoc />
    public partial class AccountCleanupAtInstall : Migration
    {
        public const int UnconfirmedDays = 14;
        public const int LinkWindowDays = 2;

        // createdBefore, linkBefore: SQL for the two cutoffs (UTC, as TimeProvider stamps them). SQL Server's here;
        // the test passes fixed times on SQLite.
        public static string Sql(string createdBefore, string linkBefore) => $"""
            DELETE FROM AspNetUsers
            WHERE EmailConfirmed = 0
              AND CreatedAt < {createdBefore}
              AND (LastAccountLinkAt IS NULL OR LastAccountLinkAt < {linkBefore})
              AND NOT EXISTS (SELECT 1 FROM Memberships m WHERE m.UserId = AspNetUsers.Id OR m.DecidedById = AspNetUsers.Id OR m.RemovedById = AspNetUsers.Id)
              AND NOT EXISTS (SELECT 1 FROM Organizations o WHERE o.RequestedById = AspNetUsers.Id)
              AND NOT EXISTS (SELECT 1 FROM AspNetUserRoles r WHERE r.UserId = AspNetUsers.Id)
              AND NOT EXISTS (SELECT 1 FROM Charges c WHERE c.StudentId = AspNetUsers.Id)
              AND NOT EXISTS (SELECT 1 FROM Enrolments e WHERE e.StudentId = AspNetUsers.Id)
              AND NOT EXISTS (SELECT 1 FROM Bookings b WHERE b.StudentId = AspNetUsers.Id)
              AND NOT EXISTS (SELECT 1 FROM StudentDiscounts d WHERE d.StudentId = AspNetUsers.Id)
              AND NOT EXISTS (SELECT 1 FROM CourseTeachers t WHERE t.TeacherId = AspNetUsers.Id)
              AND NOT EXISTS (SELECT 1 FROM CourseGroups g WHERE g.TeacherId = AspNetUsers.Id)
              AND NOT EXISTS (SELECT 1 FROM Payments p WHERE p.RecordedById = AspNetUsers.Id);
            """;

        public static string SqlServerSql =>
            Sql($"DATEADD(day, -{UnconfirmedDays}, SYSUTCDATETIME())", $"DATEADD(day, -{LinkWindowDays}, SYSUTCDATETIME())");

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SqlServerSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
