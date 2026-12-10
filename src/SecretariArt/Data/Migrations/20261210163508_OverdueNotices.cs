using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecretariArt.Data.Migrations
{
    /// <inheritdoc />
    public partial class OverdueNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "OverdueNoticeSentAt",
                table: "Charges",
                type: "datetime2",
                nullable: true);

            // Charges already past their due date when this runs count as told: otherwise the first hourly run would
            // send an overdue email for every unpaid fee of the last week at once, to people the office may already
            // have spoken to (and to the demo and QA mailboxes). Only due dates that pass from now on get a notice.
            // "Past" by the school's calendar (SchoolTime: Europe/Athens, which SQL Server calls GTB Standard Time).
            migrationBuilder.Sql(
                "UPDATE [Charges] SET [OverdueNoticeSentAt] = SYSUTCDATETIME() " +
                "WHERE [DueOn] < CAST(SYSUTCDATETIME() AT TIME ZONE 'UTC' AT TIME ZONE 'GTB Standard Time' AS date);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OverdueNoticeSentAt",
                table: "Charges");
        }
    }
}
