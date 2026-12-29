using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecretariArt.Data.Migrations
{
    // Membership history, step 3: the MembershipEvent table, and what the membership rows already kept, filled in as
    // events marked FromBefore (owner, 28 Dec, Q4: "earlier changes weren't recorded one by one"). The rows keep only the
    // latest of each (asked, decided, turned down, removed), so that's all there is to fill in. It only adds rows, once;
    // Down drops the table, filled-in rows with it. The alternate key on Memberships (Id, OrganizationId) is what the
    // events' foreign key points at, so an event's school is always its membership's.
    /// <inheritdoc />
    public partial class MembershipEvents : Migration
    {
        // From each membership row (MembershipHistoryTests runs this on SQLite against rows of every kind):
        // - Asked (teachers and students: admins are appointed, never asked): at RequestedAt, by the person. A re-opened
        //   row asked again after a removal or a turn-down no later than RequestedAt; when both are, the later one. A
        //   turn-down after RequestedAt answered this request, so it doesn't compete (removed, asked again, turned down
        //   is still "asked again after removal").
        // - Approved (teachers and students, Active or Removed, with a DecidedAt): at DecidedAt, by DecidedById (empty
        //   when it wasn't recorded yet).
        // - Turned down (LastRejectedAt): at LastRejectedAt, with RejectionReason. Who: DecidedById while the row is
        //   Rejected, or Pending (asking again after a turn-down keeps who turned it down; after a removal it's cleared);
        //   on an approved row DecidedById is the approver, so nobody.
        // - Removed (RemovedAt, any role): at RemovedAt, by RemovedById.
        // - An admin role (Active or Removed): made admin by DecidedById at DecidedAt; with nobody recorded and held by
        //   the person who asked for the school, its first admin (the platform approved it; nobody named); otherwise
        //   made admin by someone not recorded (before B6 step 6).
        public const string BackfillSql = """
            INSERT INTO MembershipEvents (OrganizationId, MembershipId, UserId, Role, Kind, At, ById, Reason, FromBefore)
            SELECT m.OrganizationId, m.Id, m.UserId, m.Role,
                   CASE
                       WHEN m.RemovedAt IS NOT NULL AND m.RemovedAt <= m.RequestedAt
                            AND (m.LastRejectedAt IS NULL OR m.LastRejectedAt <= m.RemovedAt OR m.LastRejectedAt > m.RequestedAt)
                            THEN 'AskedAgainAfterRemoval'
                       WHEN m.LastRejectedAt IS NOT NULL AND m.LastRejectedAt <= m.RequestedAt THEN 'AskedAgainAfterTurnDown'
                       ELSE 'Asked'
                   END,
                   m.RequestedAt, m.UserId, NULL, 1
            FROM Memberships m
            WHERE m.Role <> 'Admin'
            UNION ALL
            SELECT m.OrganizationId, m.Id, m.UserId, m.Role, 'Approved', m.DecidedAt, m.DecidedById, NULL, 1
            FROM Memberships m
            WHERE m.Role <> 'Admin' AND m.Status IN ('Active', 'Removed') AND m.DecidedAt IS NOT NULL
            UNION ALL
            SELECT m.OrganizationId, m.Id, m.UserId, m.Role, 'TurnedDown', m.LastRejectedAt,
                   CASE WHEN m.Status IN ('Rejected', 'Pending') THEN m.DecidedById END, m.RejectionReason, 1
            FROM Memberships m
            WHERE m.LastRejectedAt IS NOT NULL
            UNION ALL
            SELECT m.OrganizationId, m.Id, m.UserId, m.Role,
                   CASE WHEN m.DecidedById IS NULL AND o.RequestedById = m.UserId THEN 'FirstAdmin' ELSE 'MadeAdmin' END,
                   COALESCE(m.DecidedAt, m.RequestedAt), m.DecidedById, NULL, 1
            FROM Memberships m
            JOIN Organizations o ON o.Id = m.OrganizationId
            WHERE m.Role = 'Admin' AND m.Status IN ('Active', 'Removed')
            UNION ALL
            SELECT m.OrganizationId, m.Id, m.UserId, m.Role, 'Removed', m.RemovedAt, m.RemovedById, NULL, 1
            FROM Memberships m
            WHERE m.RemovedAt IS NOT NULL;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_Memberships_Id_OrganizationId",
                table: "Memberships",
                columns: new[] { "Id", "OrganizationId" });

            migrationBuilder.CreateTable(
                name: "MembershipEvents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    MembershipId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ById = table.Column<string>(type: "nvarchar(450)", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    FromBefore = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MembershipEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MembershipEvents_AspNetUsers_ById",
                        column: x => x.ById,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MembershipEvents_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MembershipEvents_Memberships_MembershipId_OrganizationId",
                        columns: x => new { x.MembershipId, x.OrganizationId },
                        principalTable: "Memberships",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MembershipEvents_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipEvents_ById",
                table: "MembershipEvents",
                column: "ById");

            migrationBuilder.CreateIndex(
                name: "IX_MembershipEvents_MembershipId_OrganizationId",
                table: "MembershipEvents",
                columns: new[] { "MembershipId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipEvents_OrganizationId_At",
                table: "MembershipEvents",
                columns: new[] { "OrganizationId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipEvents_OrganizationId_UserId_At",
                table: "MembershipEvents",
                columns: new[] { "OrganizationId", "UserId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipEvents_UserId",
                table: "MembershipEvents",
                column: "UserId");

            migrationBuilder.Sql(BackfillSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MembershipEvents");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Memberships_Id_OrganizationId",
                table: "Memberships");
        }
    }
}
