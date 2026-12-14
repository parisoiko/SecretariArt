using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SecretariArt.Data;
using SecretariArt.Data.Migrations;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// Greek step 5 (default 9): a draft's reasons are phrases in DraftGap.Wording. The migration converts the two reasons
// that were always the same words, keeps the English of the rest, and puts the English back on the way down.
public sealed class DraftGapWordingTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;

    public DraftGapWordingTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
    }

    // The fixed reasons are the generator's words and phrases exactly: what the old code wrote, and what the new one
    // stores (Phrase.ToJson).
    [Fact]
    public void TheFixedReasons_AreTheGeneratorsOwn()
    {
        Assert.Equal(
            [
                ("The generator ran out of time before finding a timetable. Try again, or place a few classes by hand first.", Phrase.Of(TimetableGenerator.OutOfTime).ToJson()),
                ("There are no classrooms yet (see Classrooms).", Phrase.Of(TimetableGenerator.NoRooms).ToJson()),
            ],
            DraftGapWording.Fixed);
        Assert.All(DraftGapWording.Fixed, f => Assert.Equal(f.English, Phrase.FromJson(f.Json)!.Words()));
    }

    // Up converts the fixed reasons only, exactly (letter case too), and keeps the rest; running it again changes nothing.
    // Down puts each converted reason's English back, and says what to do for a reason only a phrase can word.
    [Fact]
    public void TheBackfill_ConvertsTheFixedReasons_AndDownPutsTheEnglishBack()
    {
        var user = new ApplicationUser { UserName = "a@test.example", Email = "a@test.example", FirstName = "a", LastName = "Test" };
        _db.Users.Add(user);
        var school = new Organization { Name = "Athens", City = "Athens", ContactEmail = "x@test.example", RequestedById = user.Id };
        _db.Organizations.Add(school);
        _db.SaveChanges();
        string[] old =
        [
            "The generator ran out of time before finding a timetable. Try again, or place a few classes by hand first.",
            "There are no classrooms yet (see Classrooms).",
            "there are no classrooms yet (see Classrooms).",
            "No time works: Anna Test teaches at another organisation at the times left. For example: …",
        ];
        var draft = new ScheduleDraft { OrganizationId = school.Id, Gaps = old.Select((r, i) => new DraftGap { GroupId = i + 1, Missing = 1, Reason = r }).ToList() };
        draft.Gaps.Add(new DraftGap { GroupId = 9, Missing = 1, Wording = Phrase.Of("Gap.NoRoomWith", PhraseArg.Features(RoomFeatures.Mirrors), PhraseArg.Name("Dance")).ToJson() });
        _db.ScheduleDrafts.Add(draft);
        _db.SaveChanges();

        Run(DraftGapWording.Backfill(sqlServer: false));
        Run(DraftGapWording.Backfill(sqlServer: false));
        _db.ChangeTracker.Clear();
        List<DraftGap> after = _db.DraftGaps.OrderBy(g => g.Id).ToList();

        Assert.Equal(["", "", old[2], old[3], ""], after.Select(g => g.Reason));
        Assert.Equal([TimetableGenerator.OutOfTime, TimetableGenerator.NoRooms, null, null, "Gap.NoRoomWith"], after.Select(g => g.Why()?.Key));
        Assert.StartsWith("Ο χρόνος της αυτόματης δημιουργίας τελείωσε", after[0].Why()!.Words(TestCulture.Greek));
        Assert.Equal("Δεν υπάρχουν ακόμη αίθουσες (δείτε την καρτέλα «Αίθουσες»).", after[1].Why()!.Words(TestCulture.Greek));

        Run(DraftGapWording.Restore(sqlServer: false));
        _db.ChangeTracker.Clear();
        Assert.Equal([old[0], old[1], old[2], old[3], DraftGapWording.Unreadable], _db.DraftGaps.OrderBy(g => g.Id).Select(g => g.Reason));
    }

    // What the migration runs on SQL Server: the column, then the backfill (case-sensitive); on the way down, the
    // English goes back before the column goes.
    [Fact]
    public void TheMigration_AddsTheColumn_ThenBackfills_AndPutsTheWordsBackOnTheWayDown()
    {
        var up = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
        Invoke("Up", up);
        Assert.Collection(up.Operations,
            op => Assert.Equal("Wording", Assert.IsType<AddColumnOperation>(op).Name),
            op => Assert.Equal(DraftGapWording.Backfill(sqlServer: true), Assert.IsType<SqlOperation>(op).Sql));
        Assert.Contains("Reason COLLATE Latin1_General_CS_AS = N'There are no classrooms yet (see Classrooms).'", DraftGapWording.Backfill(sqlServer: true));

        var down = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
        Invoke("Down", down);
        Assert.Collection(down.Operations,
            op => Assert.Equal(DraftGapWording.Restore(sqlServer: true), Assert.IsType<SqlOperation>(op).Sql),
            op => Assert.Equal("Wording", Assert.IsType<DropColumnOperation>(op).Name));
    }

    // The SQL as the migration runs it: ExecuteSqlRaw would read the phrases' JSON braces as parameters.
    private void Run(string sql) => _db.Database.ExecuteSqlRaw(sql.Replace("{", "{{").Replace("}", "}}"));

    private static void Invoke(string method, MigrationBuilder builder) =>
        typeof(DraftGapWording).GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(new DraftGapWording(), [builder]);

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
