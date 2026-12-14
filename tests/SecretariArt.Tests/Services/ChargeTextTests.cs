using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SecretariArt.Data;
using SecretariArt.Data.Migrations;
using SecretariArt.Models;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Services;

// Greek step 3 (plan, default 8): a charge billing makes is worded when shown, in the reader's language, from what it
// stores (the course's or bundle's name as billed, the month, the classes and their price). A one-off charge is what
// the admin typed, in every language.
public class ChargeTextTests
{
    private static readonly DateOnly December = new(2026, 12, 1), November = new(2026, 11, 1);

    private static Charge Monthly(string course, DateOnly month) =>
        new() { Kind = ChargeKind.Monthly, ItemName = course, Month = month, BaseAmount = 180, Amount = 180 };

    [Fact]
    public void ADecemberFee_ReadsInEachReadersLanguage()
    {
        Charge fee = Monthly("Acting I", December);

        // Giorgos reads Greek, Eleni English: the same stored charge.
        Assert.Equal("Acting I, Δεκέμβριος 2026", fee.Describe(TestCulture.Greek));
        Assert.Equal("Acting I, December 2026", fee.Describe(TestCulture.English));
        // Without a culture, English, whatever the thread's (notices and admin pages until Greek steps 5–7).
        Assert.Equal("Acting I, December 2026", TestCulture.In(TestCulture.Greek, () => fee.Describe()));
    }

    [Fact]
    public void BundleAndPerClassCharges_ReadInEachLanguage_WithGreekCounts()
    {
        var bundle = new Charge { Kind = ChargeKind.Bundle, ItemName = "Year 1 – Acting", Month = November, BaseAmount = 180 };
        Assert.Equal("Year 1 – Acting (bundle), November 2026", bundle.Describe(TestCulture.English));
        Assert.Equal("Year 1 – Acting (πακέτο μαθημάτων), Νοέμβριος 2026", bundle.Describe(TestCulture.Greek));

        Charge PerClass(int classes, decimal price) => new()
        {
            Kind = ChargeKind.PerClass, ItemName = "Contemporary", Month = November, Classes = classes, BaseAmount = classes * price,
        };
        Assert.Equal("Contemporary, November 2026: 4 classes × €12.00", PerClass(4, 12).Describe(TestCulture.English));
        Assert.Equal("Contemporary, Νοέμβριος 2026: 4 ώρες μαθήματος × 12,00 €", PerClass(4, 12).Describe(TestCulture.Greek));
        Assert.Equal("Contemporary, November 2026: 1 class × €1,234.50", PerClass(1, 1234.5m).Describe(TestCulture.English));
        Assert.Equal("Contemporary, Νοέμβριος 2026: 1 ώρα μαθήματος × 1.234,50 €", PerClass(1, 1234.5m).Describe(TestCulture.Greek));
    }

    [Fact]
    public void AOneOffCharge_IsAsTyped_InEveryLanguage()
    {
        var typed = new Charge { Kind = ChargeKind.Other, Description = "Registration fee 2026–27", Month = December, ItemName = "ignored" };
        Assert.Equal("Registration fee 2026–27", typed.Describe(TestCulture.Greek));
        Assert.Equal("Registration fee 2026–27", typed.Describe(TestCulture.English));

        // An automatic charge from before this step that couldn't be read back keeps its stored English.
        var old = new Charge { Kind = ChargeKind.Monthly, Description = "Acting I, December 2026", Month = December };
        Assert.Equal("Acting I, December 2026", old.Describe(TestCulture.Greek));
    }

    [Fact]
    public void AChargesState_ReadsInEachLanguage()
    {
        var charge = new Charge { Kind = ChargeKind.Other, Description = "x", Amount = 180, DueOn = new DateOnly(2026, 12, 3) };
        var today = new DateOnly(2026, 12, 14);

        Assert.Equal("Overdue since Thu 3 Dec", PaymentDisplay.State(charge, today).Text);
        Assert.Equal("Ληξιπρόθεσμη από Πέμ 3 Δεκ", PaymentDisplay.State(charge, today, TestCulture.Greek).Text);
        Assert.Equal("Προθεσμία: Πέμ 3 Δεκ", PaymentDisplay.State(charge, new DateOnly(2026, 12, 1), TestCulture.Greek).Text);
        Assert.Equal("Τραπεζική μεταφορά", PaymentMethod.BankTransfer.Display(TestCulture.Greek));
        Assert.Equal("Bank transfer", PaymentMethod.BankTransfer.Display());
    }

    // ---- The migration's backfill ----

    // Charges as billing stored them before this step, on SQLite: each becomes the stored parts, reads the same in
    // English as its old words did, and reads Greek in Greek. Ones whose words don't start with their course's or
    // bundle's current name exactly (renamed since, even in case only, or deleted) and one-off charges are left as they were.
    [Fact]
    public void TheBackfill_TurnsStoredEnglishIntoParts_ThatReadTheSame()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using var db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();

        var student = new ApplicationUser { UserName = "s@test.example", Email = "s@test.example", FirstName = "S" };
        db.Users.Add(student);
        db.SaveChanges();
        var school = new Organization { Name = "Athens Drama School", City = "Athens", ContactEmail = "o@test.example", RequestedById = student.Id };
        db.Organizations.Add(school);
        db.SaveChanges();
        var acting = new Course { OrganizationId = school.Id, Name = "Acting I", Price = 180 };
        var contemporary = new Course { OrganizationId = school.Id, Name = "Contemporary", Price = 12.5m };
        var renamed = new Course { OrganizationId = school.Id, Name = "Voice (new name)", Price = 100 };
        // Renamed after billing to a name the old words start with, and one that differs only in case.
        var ballet = new Course { OrganizationId = school.Id, Name = "Ballet", Price = 60 };
        var lowered = new Course { OrganizationId = school.Id, Name = "acting II", Price = 90 };
        var year1 = new Bundle { OrganizationId = school.Id, Name = "Year 1 – Acting", MonthlyPrice = 180 };
        db.AddRange(acting, contemporary, renamed, ballet, lowered, year1);
        db.SaveChanges();

        Charge Old(ChargeKind kind, string description, int? courseId = null, int? bundleId = null, DateOnly? month = null,
            int? classes = null, decimal baseAmount = 180) => new()
        {
            OrganizationId = school.Id, StudentId = student.Id, Kind = kind, Description = description, CourseId = courseId,
            BundleId = bundleId, Month = month, Classes = classes, BaseAmount = baseAmount, Amount = baseAmount, DueOn = new DateOnly(2026, 12, 5),
        };
        Charge[] charges =
        [
            Old(ChargeKind.Monthly, "Acting I, December 2026", acting.Id, month: December),
            Old(ChargeKind.Bundle, "Year 1 – Acting (bundle), November 2026", bundleId: year1.Id, month: November),
            Old(ChargeKind.PerClass, "Contemporary, November 2026: 3 classes × €12.50", contemporary.Id, month: November, classes: 3, baseAmount: 37.5m),
            Old(ChargeKind.PerClass, "Contemporary, November 2026: 1 class × €12.50", contemporary.Id, month: November, classes: 1, baseAmount: 12.5m),
            Old(ChargeKind.Monthly, "Voice, December 2026", renamed.Id, month: December),
            Old(ChargeKind.Monthly, "Gone, December 2026", 9999, month: December),
            Old(ChargeKind.Monthly, "Ballet, Beginners, December 2026", ballet.Id, month: December),
            Old(ChargeKind.Monthly, "Acting II, December 2026", lowered.Id, month: December),
            Old(ChargeKind.PerClass, "Contemporary, November 2026: 100 classes × €1,250.00", contemporary.Id, month: November, classes: 100, baseAmount: 125000m),
            Old(ChargeKind.Other, "Registration fee 2026–27"),
        ];
        string[] before = charges.Select(c => c.Description).ToArray();
        db.Charges.AddRange(charges);
        db.SaveChanges();

        db.Database.ExecuteSqlRaw(ChargeItemName.Backfill(sqlServer: false));

        db.ChangeTracker.Clear();
        List<Charge> after = db.Charges.OrderBy(c => c.Id).ToList();
        Assert.Equal(before, after.Select(c => c.Describe(TestCulture.English)));
        Assert.Equal(["Acting I", "Year 1 – Acting", "Contemporary", "Contemporary", null, null, null, null, "Contemporary", null],
            after.Select(c => c.ItemName));
        Assert.Equal(["", "", "", "", "Voice, December 2026", "Gone, December 2026", "Ballet, Beginners, December 2026",
            "Acting II, December 2026", "", "Registration fee 2026–27"], after.Select(c => c.Description));
        Assert.Equal(
            ["Acting I, Δεκέμβριος 2026", "Year 1 – Acting (πακέτο μαθημάτων), Νοέμβριος 2026",
             "Contemporary, Νοέμβριος 2026: 3 ώρες μαθήματος × 12,50 €", "Contemporary, Νοέμβριος 2026: 1 ώρα μαθήματος × 12,50 €",
             "Voice, December 2026", "Gone, December 2026", "Ballet, Beginners, December 2026", "Acting II, December 2026",
             "Contemporary, Νοέμβριος 2026: 100 ώρες μαθήματος × 1.250,00 €", "Registration fee 2026–27"],
            after.Select(c => c.Describe(TestCulture.Greek)));

        // Run again (a second start, or a charge made since): nothing changes.
        db.Database.ExecuteSqlRaw(ChargeItemName.Backfill(sqlServer: false));
        db.ChangeTracker.Clear();
        Assert.Equal(before, db.Charges.OrderBy(c => c.Id).AsEnumerable().Select(c => c.Describe(TestCulture.English)));
    }

    // What the migration runs: the column, then SQL Server's backfill (the same statements, with LEN and +); and on
    // the way down, the English words are put back before the column goes.
    [Fact]
    public void TheMigration_AddsTheColumn_ThenBackfills_AndPutsTheWordsBackOnTheWayDown()
    {
        var up = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
        Invoke("Up", up);
        Assert.Collection(up.Operations,
            op => Assert.Equal("ItemName", Assert.IsType<AddColumnOperation>(op).Name),
            op => Assert.Equal(ChargeItemName.Backfill(sqlServer: true), Assert.IsType<SqlOperation>(op).Sql));
        // The whole stored words, case-sensitively, against what billing wrote (the same words Down puts back).
        Assert.Contains("Charges.Description COLLATE Latin1_General_CS_AS = CONCAT(Courses.Name,", ChargeItemName.Backfill(sqlServer: true));
        Assert.Contains(ChargeItemName.English(true, "Bundles.Name"), ChargeItemName.Backfill(sqlServer: true));
        Assert.Contains(ChargeItemName.English(true, "Charges.ItemName"), ChargeItemName.Restore);

        var down = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
        Invoke("Down", down);
        Assert.Collection(down.Operations,
            op => Assert.Equal(ChargeItemName.Restore, Assert.IsType<SqlOperation>(op).Sql),
            op => Assert.Equal("ItemName", Assert.IsType<DropColumnOperation>(op).Name));
    }

    private static void Invoke(string method, MigrationBuilder builder) =>
        typeof(ChargeItemName).GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(new ChargeItemName(), [builder]);

    // QA L8: the discounts taken off read with the reader's decimal mark; the names stay as typed, and so does a
    // number inside a name.
    [Theory]
    [InlineData("Staff family 12.5%", "Staff family 12.5%", "Staff family 12,5%")]
    [InlineData("Siblings 25%, Staff family 12.5%", "Siblings 25%, Staff family 12.5%", "Siblings 25%, Staff family 12,5%")]
    [InlineData("Plan 2.5 for 1.25 years 7.75%", "Plan 2.5 for 1.25 years 7.75%", "Plan 2.5 for 1.25 years 7,75%")]
    public void ADiscountNote_ReadsInEachLanguage(string stored, string english, string greek)
    {
        var charge = new Charge { Kind = ChargeKind.Monthly, DiscountNote = stored };

        Assert.Equal(english, charge.DiscountText(TestCulture.English));
        Assert.Equal(greek, charge.DiscountText(TestCulture.Greek));
        Assert.Null(new Charge().DiscountText(TestCulture.Greek));
    }
}
