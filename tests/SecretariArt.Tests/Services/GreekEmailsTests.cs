using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.Tests.Integration;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Services;

// Greek step 7 (owner, Q3 A and Q5 A): every notification email in its reader's own language, chosen as the bell's is
// (the language saved on the account, else English; Greek off: English), whoever pressed and in whatever language the
// worker's thread happens to run. The language goes with the email's words to the outbox, so the worker writes merged
// and "more news" emails in it without a request. Athens: Eleni (admin, English), Giorgos (student, Greek), Maria
// (student, never chose), Dimitra (teacher, Greek). The clock starts on Tuesday 1 September 2026, 12:00 in Athens.
public sealed class GreekEmailsTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly CapturedEmails _sent = new();
    private readonly NotificationService _notifications;
    private readonly ScheduleService _schedule;
    private readonly MembershipService _memberships;
    private readonly OrganizationService _organizations;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sa-greek-emails-" + Guid.NewGuid().ToString("N"));

    private readonly int _athens, _hall, _actingA;
    private readonly ApplicationUser _eleni, _giorgos, _maria, _dimitra;

    private const string School = "Athens Drama School";

    public GreekEmailsTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();

        _notifications = TestEmail.Notifications(_db, _clock);
        var billing = new BillingService(_db, _notifications, _clock, TestText.Payments);
        var rules = new RulesService(_db, _clock, TestText.Admin);
        _schedule = new ScheduleService(_db, rules, _notifications, _clock, TestText.Schedule);
        _memberships = new MembershipService(_db, _clock, _notifications, billing, TestEmail.Settings(), TestText.Account, TestText.Admin);
        _organizations = new OrganizationService(_db, new InviteCodeGenerator(), _clock, _notifications, TestEmail.Outbox(_db, _clock),
            TestText.Account, TestText.Admin);

        _eleni = AddUser("Eleni", Languages.English);
        _giorgos = AddUser("Giorgos", Languages.Greek);
        _maria = AddUser("Maria", null);
        _dimitra = AddUser("Dimitra", Languages.Greek);
        _athens = AddOrganization(School);
        Assert.True(rules.SaveAsync(_athens, new RulesInput(
            TeachingDays.Monday | TeachingDays.Tuesday | TeachingDays.Wednesday | TeachingDays.Thursday | TeachingDays.Friday,
            new TimeOnly(9, 0), new TimeOnly(21, 0), 15, 45, 180, 1, 3, 15, 6, null, null)).Result.Succeeded);
        AddRole(_eleni, MembershipRole.Admin);
        AddRole(_giorgos, MembershipRole.Student);
        AddRole(_maria, MembershipRole.Student);
        AddRole(_dimitra, MembershipRole.Teacher);
        _hall = AddRoom("Main stage");
        _actingA = AddGroup("Acting I", "A", _dimitra);
        Enrol(_giorgos, _actingA);
        Enrol(_maria, _actingA);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // ---- Setup helpers ----

    private ApplicationUser AddUser(string name, string? language)
    {
        var user = new ApplicationUser
        {
            EmailConfirmed = true, UserName = $"{name.ToLowerInvariant()}@test.example", Email = $"{name.ToLowerInvariant()}@test.example",
            FirstName = name, LastName = "Test", Language = language,
        };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private int AddOrganization(string name)
    {
        var organization = new Organization
        {
            Name = name, City = "Athens", ContactEmail = "x@test.example", Status = OrganizationStatus.Active,
            InviteCode = "ATHENS26", RequestedById = _eleni.Id,
        };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        return organization.Id;
    }

    private void AddRole(ApplicationUser user, MembershipRole role)
    {
        _db.Memberships.Add(new Membership { UserId = user.Id, OrganizationId = _athens, Role = role, Status = MembershipStatus.Active });
        _db.SaveChanges();
    }

    private int AddRoom(string name)
    {
        var room = new Classroom { OrganizationId = _athens, Name = name, Capacity = 30 };
        _db.Classrooms.Add(room);
        _db.SaveChanges();
        return room.Id;
    }

    private int AddGroup(string course, string group, ApplicationUser teacher)
    {
        var c = new Course { OrganizationId = _athens, Name = course, SessionMinutes = 60, SessionsPerWeek = 2, Pricing = CoursePricing.Monthly, Price = 60 };
        c.Teachers.Add(new CourseTeacher { TeacherId = teacher.Id });
        var g = new CourseGroup { OrganizationId = _athens, Course = c, Name = group, Capacity = 10, TeacherId = teacher.Id };
        _db.AddRange(c, g);
        _db.SaveChanges();
        return g.Id;
    }

    private void Enrol(ApplicationUser student, int groupId)
    {
        CourseGroup group = _db.CourseGroups.Single(g => g.Id == groupId);
        _db.Enrolments.Add(new Enrolment { OrganizationId = _athens, StudentId = student.Id, CourseId = group.CourseId, GroupId = groupId });
        _db.SaveChanges();
    }

    private async Task<int> ClassAsync(DayOfWeek day, int hour)
    {
        ServiceResult created = await _schedule.CreateAsync(_athens, new SessionInput(_actingA, _hall, day, new TimeOnly(hour, 0)));
        Assert.True(created.Succeeded, created.Error);
        _db.OutgoingEmails.ExecuteDelete();
        _db.Notifications.ExecuteDelete();
        return created.CreatedId!.Value;
    }

    private async Task MoveAsync(int classId, DayOfWeek day, int hour) =>
        Assert.True((await _schedule.UpdateAsync(_athens, classId, new SessionInput(_actingA, _hall, day, new TimeOnly(hour, 0)))).Succeeded);

    private EmailOutboxSender Worker() =>
        TestEmail.Worker(_db, _clock, _sent, Options.Create(new EmailSettings { PublicUrl = TestEmail.PublicUrl, GroupMinutes = 10 }));

    // Latin-letter words left in a Greek text once the typed names, the site's name, "email" and the links are out.
    private static List<string> EnglishWords(string text, params string[] typed)
    {
        text = Regex.Replace(text, @"https?://\S+", " ");
        foreach (string name in typed.Concat(["SecretariArt", "email"]).OrderByDescending(n => n.Length))
        {
            text = text.Replace(name, " ");
        }
        return [.. Regex.Matches(text, @"(?<![\p{L}\p{N}])[A-Za-z]{2,}(?![\p{L}\p{N}])").Select(m => m.Value)];
    }

    // The HTML part as a reader sees it: no tags, entities decoded, white space as single spaces.
    private static string Visible(string html) =>
        Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, "<style.*?</style>", " ", RegexOptions.Singleline), "<[^>]+>", " ")), @"\s+", " ");

    // Both parts say the same: every line of the text part is in the HTML part (a line "words: address" as its words,
    // and the address as a link).
    private static void AssertBothPartsAgree(EmailMessage email)
    {
        string html = Visible(email.HtmlBody!);
        foreach (string raw in email.Body.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line == "--")
            {
                continue;
            }
            Match linked = Regex.Match(line, @"^(.*?):?\s*(https://\S+)$");
            if (linked.Success)
            {
                Assert.Contains($"href=\"{linked.Groups[2].Value}\"", WebUtility.HtmlDecode(email.HtmlBody!));
                line = linked.Groups[1].Value.Trim();
                if (line.Length == 0)
                {
                    continue;
                }
            }
            Assert.Contains(Regex.Replace(line, @"\s+", " "), html);
        }
    }

    // ---- One action, two languages ----

    // The plan's example: Eleni (English) moves Acting I A. Giorgos and Dimitra read their email in Greek, Maria (never
    // chose) in English: subject, greeting, body, footer, turn-off link, sender's name and the HTML's lang, both parts.
    [Fact]
    public async Task OneClassMoved_EachReaderGetsTheirOwnLanguage_InBothParts()
    {
        int classId = await ClassAsync(DayOfWeek.Monday, 10);
        await MoveAsync(classId, DayOfWeek.Wednesday, 11);
        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(3, (await Worker().SendDueAsync()).Sent);

        EmailMessage greek = Assert.Single(_sent.To(_giorgos.Email!));
        Assert.Equal("Athens Drama School: άλλαξαν οι ώρες μαθημάτων σας", greek.Subject);
        Assert.Equal("Athens Drama School μέσω SecretariArt", greek.FromName);
        Assert.Equal(
            "Γεια σας,\n\n" +
            "Η ώρα μαθήματος Acting I (τμήμα A) μεταφέρθηκε. Πριν: Δευτέρα 10:00–11:00, στην αίθουσα Main stage. " +
            "Τώρα: Τετάρτη 11:00–12:00, στην αίθουσα Main stage.\n\n" +
            $"Οι ώρες μαθημάτων σας βρίσκονται στο Πρόγραμμα:\n{TestEmail.PublicUrl}/schedule\n\n" +
            "-- \n" +
            "Λαμβάνετε αυτό το email επειδή έχετε τον ρόλο «Σπουδαστής» στη σχολή Athens Drama School.\n" +
            "Στάλθηκε από το SecretariArt για τη σχολή Athens Drama School.\n" +
            "Οι απαντήσεις σε αυτό το email δεν διαβάζονται: επικοινωνήστε απευθείας με τη σχολή Athens Drama School.\n",
            Regex.Replace(greek.Body, @"Απενεργοποίηση των email για αλλαγές στις ώρες μαθημάτων: \S+\nΡυθμίσεις email: \S+\n$", ""));
        Assert.Matches(@"\nΑπενεργοποίηση των email για αλλαγές στις ώρες μαθημάτων: https://\S+/emails/turn-off\?token=\S+\nΡυθμίσεις email: https://\S+/account/emails\n$",
            greek.Body);
        Assert.Contains("<html lang=\"el-GR\">", greek.HtmlBody);
        Assert.Contains("Άνοιγμα του Προγράμματος</a>", greek.HtmlBody);
        Assert.Contains("Ή ανοίξτε αυτή τη διεύθυνση:", greek.HtmlBody);
        Assert.Empty(EnglishWords(greek.Body + " " + Visible(greek.HtmlBody!), School, "Acting I", "Main stage", "A"));
        AssertBothPartsAgree(greek);
        // The one-click header is the same in every language.
        Assert.StartsWith($"<{TestEmail.PublicUrl}/emails/turn-off/one-click?token=", greek.Headers!["List-Unsubscribe"]);
        Assert.Equal("List-Unsubscribe=One-Click", greek.Headers["List-Unsubscribe-Post"]);

        EmailMessage teacher = Assert.Single(_sent.To(_dimitra.Email!));
        Assert.Contains("Λαμβάνετε αυτό το email επειδή έχετε τον ρόλο «Εκπαιδευτικός» στη σχολή Athens Drama School.", teacher.Body);

        EmailMessage english = Assert.Single(_sent.To(_maria.Email!));
        Assert.Equal("Athens Drama School: your classes changed", english.Subject);
        Assert.Equal("Athens Drama School via SecretariArt", english.FromName);
        Assert.StartsWith("Hello Maria,\n\nActing I (group A) moved from Monday 10:00–11:00 in Main stage to Wednesday 11:00–12:00 in Main stage.\n\n" +
                          "Your classes are on My schedule:", english.Body);
        Assert.Contains("You get this email because you're a student at Athens Drama School.\nSent by SecretariArt for Athens Drama School.\n", english.Body);
        Assert.Contains("Turn off emails about class changes: https://", english.Body);
        Assert.Contains("<html lang=\"en-GB\">", english.HtmlBody);
        Assert.DoesNotMatch(@"\p{IsGreek}", english.Body + english.HtmlBody + english.FromName);
        AssertBothPartsAgree(english);
    }

    // With Greek off (production until step 8), everyone's email is English, whatever they chose.
    [Fact]
    public async Task WithGreekOff_EveryEmailIsEnglish()
    {
        var notifications = new NotificationService(_db, _clock, TestEmail.Localization(greek: false), TestEmail.Outbox(_db, _clock),
            TestEmail.Settings(), TestEmail.TurnOffTokens());

        await notifications.AddAsync([_giorgos.Id], _athens, NotificationKind.PaymentReceived,
            Wording.Of(c => Languages.Of(c) == Languages.Greek ? "Athens Drama School: πληρωμή." : "Athens Drama School: payment received."), "/payments");
        await _db.SaveChangesAsync();

        EmailMessage email = Assert.Single(TestEmail.Queued(_db, _giorgos.Email));
        Assert.Equal("Athens Drama School: payment received", email.Subject);
        Assert.DoesNotMatch(@"\p{IsGreek}", email.Body + email.HtmlBody);
    }

    // The footer's reason, every way it can be said, in Greek: roles held (one, several), roles held before, and none.
    [Fact]
    public void TheFootersReason_IsWordedInGreek()
    {
        CultureInfo el = TestCulture.Greek;
        Assert.Equal("Λαμβάνετε αυτό το email επειδή έχετε τους ρόλους «Εκπαιδευτικός» και «Σπουδαστής» στη σχολή X.",
            NotificationService.Why("X", [MembershipRole.Student, MembershipRole.Teacher], [], null, el));
        Assert.Equal("Λαμβάνετε αυτό το email επειδή είχατε τον ρόλο «Σπουδαστής» στη σχολή X.",
            NotificationService.Why("X", [], [MembershipRole.Student], null, el));
        Assert.Equal("Λαμβάνετε αυτό το email επειδή ζητήσατε ένταξη στη σχολή X.",
            NotificationService.Why("X", [], [], NotificationEmails.For(NotificationKind.JoinTurnedDown)!.WhyWithoutRole, el));
        Assert.Equal("Λαμβάνετε αυτό το email επειδή ζητήσατε την καταχώριση του οργανισμού X στο SecretariArt.",
            NotificationService.Why("X", [], [], NotificationEmails.For(NotificationKind.OrganizationTurnedDown)!.WhyWithoutRole, el));
        Assert.Equal("Λαμβάνετε αυτό το email λόγω του λογαριασμού σας στη σχολή X.", NotificationService.Why("X", [], [], null, el));
        // English, as it always read.
        Assert.Equal("You get this email because you're an admin and teacher at X.",
            NotificationService.Why("X", [MembershipRole.Teacher, MembershipRole.Admin], [], null, TestCulture.English));
    }

    // ---- Grouped and "more news" emails, written by the worker ----

    // Three moves in six minutes: the worker merges each person's into one email, worded in that person's language.
    [Fact]
    public async Task AMergedEmail_IsInEachReadersLanguage()
    {
        int classId = await ClassAsync(DayOfWeek.Monday, 10);
        await MoveAsync(classId, DayOfWeek.Tuesday, 10);
        _clock.Advance(TimeSpan.FromMinutes(3));
        await MoveAsync(classId, DayOfWeek.Wednesday, 10);
        _clock.Advance(TimeSpan.FromMinutes(3));
        await MoveAsync(classId, DayOfWeek.Thursday, 10);
        _clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(new OutboxRun(3, 0, 0, Merged: 6), await Worker().SendDueAsync());

        EmailMessage greek = Assert.Single(_sent.To(_giorgos.Email!));
        Assert.Equal("Athens Drama School: 3 αλλαγές στο πρόγραμμά σας", greek.Subject);
        Assert.Equal("Athens Drama School μέσω SecretariArt", greek.FromName);
        Assert.StartsWith("Γεια σας,\n\nΗ ώρα μαθήματος Acting I (τμήμα A) μεταφέρθηκε. Πριν: Δευτέρα", greek.Body);
        Assert.Contains("Τώρα: Πέμπτη 10:00–11:00, στην αίθουσα Main stage.\n\nΟι ώρες μαθημάτων σας βρίσκονται στο Πρόγραμμα:", greek.Body);
        // All three are class changes: the switch for them, in Greek, and the one-click header.
        Assert.Contains("Απενεργοποίηση των email για αλλαγές στις ώρες μαθημάτων: https://", greek.Body);
        Assert.NotNull(greek.Headers);
        Assert.Contains("<html lang=\"el-GR\">", greek.HtmlBody);
        Assert.Empty(EnglishWords(greek.Body + " " + Visible(greek.HtmlBody!), School, "Acting I", "Main stage", "A"));
        AssertBothPartsAgree(greek);

        EmailMessage english = Assert.Single(_sent.To(_maria.Email!));
        Assert.Equal("Athens Drama School: 3 changes to your classes", english.Subject);
        Assert.DoesNotMatch(@"\p{IsGreek}", english.Body + english.HtmlBody);
    }

    // Giorgos switches to Greek between two changes: the merged email's own words are all in his language now (the
    // newest change's): subject, the lead before the button, the button. Each change keeps the words it was written in.
    [Fact]
    public async Task ALanguageSwitchBetweenTwoChanges_GivesOneLanguageAroundThem()
    {
        _giorgos.Language = Languages.English;
        _db.SaveChanges();
        int classId = await ClassAsync(DayOfWeek.Monday, 10);
        await MoveAsync(classId, DayOfWeek.Tuesday, 10);
        _giorgos.Language = Languages.Greek;
        _db.SaveChanges();
        await MoveAsync(classId, DayOfWeek.Wednesday, 10);
        _clock.Advance(TimeSpan.FromMinutes(10));
        await Worker().SendDueAsync();

        EmailMessage email = Assert.Single(_sent.To(_giorgos.Email!));
        Assert.Equal("Athens Drama School: 2 αλλαγές στο πρόγραμμά σας", email.Subject);
        Assert.Contains("Acting I (group A) moved from Monday 10:00–11:00 in Main stage to Tuesday 10:00–11:00 in Main stage.", email.Body);
        Assert.Contains("Η ώρα μαθήματος Acting I (τμήμα A) μεταφέρθηκε.", email.Body);
        Assert.Contains($"\n\nΟι ώρες μαθημάτων σας βρίσκονται στο Πρόγραμμα:\n{TestEmail.PublicUrl}/schedule\n", email.Body);
        Assert.Contains("Άνοιγμα του Προγράμματος</a>", email.HtmlBody);
        Assert.DoesNotContain("My schedule", email.Body + email.HtmlBody);
        // QA L11: the English change inside the Greek email is marked English in the HTML part; the Greek one isn't marked.
        Assert.Matches(@"<p [^>]*lang=""en""[^>]*>Acting I \(group A\) moved from", email.HtmlBody);
        Assert.Matches("<p style=\"[^\"]*\">Η ώρα μαθήματος Acting I", email.HtmlBody);

        // Without an address for the site, the page is named in a sentence of its own: once, in the newest's language.
        EmailContent english = new() { Subject = "S", Greeting = "Hello,", Why = "W", Paragraphs = ["One.", "Your classes are on My schedule."] };
        EmailContent greek = english with { Language = Languages.Greek, Paragraphs = ["Δύο.", "Οι ώρες μαθημάτων σας βρίσκονται στο Πρόγραμμα."] };
        Assert.Equal(["One.", "Δύο.", "Οι ώρες μαθημάτων σας βρίσκονται στο Πρόγραμμα."], EmailDigest.Merge([english, greek]).Paragraphs);
        Assert.Equal([Languages.English, null, null], EmailDigest.Merge([english, greek]).ParagraphLanguages);
        Assert.Empty(EmailDigest.Merge([english, english with { Paragraphs = ["Two."] }]).ParagraphLanguages);
    }

    // The worker has no request: a run whose thread happens to be Greek still writes English to an English reader (and
    // Greek to a Greek one). Only the language stored with each email counts.
    [Fact]
    public async Task AWorkerRunningInGreek_StillWritesEnglishToAnEnglishReader()
    {
        int classId = await ClassAsync(DayOfWeek.Monday, 10);
        await MoveAsync(classId, DayOfWeek.Tuesday, 10);
        await MoveAsync(classId, DayOfWeek.Wednesday, 10);
        _clock.Advance(TimeSpan.FromMinutes(10));

        (CultureInfo culture, CultureInfo ui) before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = TestCulture.Greek;
        try
        {
            Assert.Equal(3, (await Worker().SendDueAsync()).Sent);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }

        EmailMessage english = Assert.Single(_sent.To(_maria.Email!));
        Assert.Equal("Athens Drama School: 2 changes to your classes", english.Subject);
        Assert.Equal("Athens Drama School via SecretariArt", english.FromName);
        Assert.DoesNotMatch(@"\p{IsGreek}", english.Body + english.HtmlBody);
        Assert.Equal("Athens Drama School: 2 αλλαγές στο πρόγραμμά σας", Assert.Single(_sent.To(_giorgos.Email!)).Subject);
    }

    // Rows queued before step 7 kept no language: they were written in English, so they go in English, merged too,
    // even to someone who has chosen Greek since.
    [Fact]
    public async Task RowsQueuedBeforeThisStep_StayEnglish()
    {
        _giorgos.Language = null;
        _db.SaveChanges();
        int classId = await ClassAsync(DayOfWeek.Monday, 10);
        await MoveAsync(classId, DayOfWeek.Tuesday, 10);
        await MoveAsync(classId, DayOfWeek.Wednesday, 10);
        // As the rows from before looked: their words, without a language.
        foreach (OutgoingEmail row in _db.OutgoingEmails.Where(e => e.UserId == _giorgos.Id).ToList())
        {
            JsonObject content = JsonNode.Parse(row.Content!)!.AsObject();
            Assert.True(content.Remove("language"));
            row.Content = content.ToJsonString();
        }
        _giorgos.Language = Languages.Greek;
        _db.SaveChanges();
        _clock.Advance(TimeSpan.FromMinutes(10));

        await Worker().SendDueAsync();

        EmailMessage email = Assert.Single(_sent.To(_giorgos.Email!));
        Assert.Equal("Athens Drama School: 2 changes to your classes", email.Subject);
        Assert.Equal("Athens Drama School via SecretariArt", email.FromName);
        Assert.StartsWith("Hello Giorgos,", email.Body);
        Assert.Contains("<html lang=\"en-GB\">", email.HtmlBody);
        Assert.DoesNotMatch(@"\p{IsGreek}", email.Body + email.HtmlBody);

        // The same for the "more news" email made from an old row.
        EmailContent old = EmailDigest.Deserialize("""{"subject":"S","greeting":"Hello Giorgos,","why":"Why.","school":"Athens Drama School","fromSchool":true}""")!;
        EmailContent overflow = EmailDigest.Overflow(old, School, TestEmail.PublicUrl);
        Assert.Equal("Athens Drama School: more news under the bell", overflow.Subject);
        Assert.Equal(Languages.English, overflow.Language);
    }

    // The 21st email of the day to a Greek reader says, in Greek, that the rest are under the bell.
    [Fact]
    public async Task TheMoreNewsEmail_IsInTheReadersLanguage()
    {
        for (int i = 1; i <= 21; i++)
        {
            int n = i;
            await _notifications.AddAsync([_giorgos.Id, _maria.Id], _athens, NotificationKind.PaymentReceived,
                Wording.Of(c => Languages.Of(c) == Languages.Greek ? $"Athens Drama School: πληρωμή {n}." : $"Athens Drama School: payment {n}."), "/payments");
        }
        await _db.SaveChangesAsync();

        await Worker().SendDueAsync();

        EmailMessage greek = _sent.To(_giorgos.Email!)[20];
        Assert.Equal("Athens Drama School: περισσότερα νέα στις Ειδοποιήσεις", greek.Subject);
        Assert.Contains("Γεια σας,\n\nΣήμερα είχατε πολλά νέα από τη σχολή Athens Drama School, γι' αυτό δεν θα σας στείλουμε άλλο email " +
                        "γι' αυτά μέχρι αύριο.\n\nΔεν χάνεται τίποτα: θα τα βρείτε όλα στις Ειδοποιήσεις, όταν συνδεθείτε στο SecretariArt.\n\n" +
                        $"Θα τα διαβάσετε όλα στις Ειδοποιήσεις:\n{TestEmail.PublicUrl}/notifications\n", greek.Body);
        Assert.Contains("Άνοιγμα των Ειδοποιήσεων</a>", greek.HtmlBody);
        Assert.Empty(EnglishWords(greek.Body + " " + Visible(greek.HtmlBody!), School));
        AssertBothPartsAgree(greek);

        Assert.Equal("Athens Drama School: more news under the bell", _sent.To(_maria.Email!)[20].Subject);
    }

    // ---- Emails with their own words ----

    // Removed as a student: the email RemovalNotice writes, in Giorgos' language.
    [Fact]
    public async Task TheRemovalEmail_IsInTheReadersLanguage()
    {
        ServiceResult removed = await _memberships.RemoveAsync(_athens, _giorgos.Id, [MembershipRole.Student], _eleni.Id);
        Assert.True(removed.Succeeded, removed.Error);

        EmailMessage email = Assert.Single(TestEmail.Queued(_db, _giorgos.Email));
        Assert.Equal("Δεν έχετε πλέον τον ρόλο «Σπουδαστής» στη σχολή Athens Drama School", email.Subject);
        Assert.Equal("Athens Drama School μέσω SecretariArt", email.FromName);
        Assert.StartsWith("Γεια σας,\n\nΔεν έχετε πλέον τον ρόλο «Σπουδαστής» στη σχολή Athens Drama School.\n\n-- \n" +
                          "Λαμβάνετε αυτό το email επειδή είχατε τον ρόλο «Σπουδαστής» στη σχολή Athens Drama School.\n", email.Body);
        Assert.Contains("<html lang=\"el-GR\">", email.HtmlBody);
        Assert.Empty(EnglishWords(email.Body + " " + Visible(email.HtmlBody!), School));
        AssertBothPartsAgree(email);
    }

    // The office email changes: a Greek admin's alert has the Greek reply line; the old address is told in the
    // language of the admin who changed it.
    [Fact]
    public async Task TheOfficeEmailChange_IsInEachAdminsLanguage_AndTheOldAddressInTheChangers()
    {
        ApplicationUser sofia = AddUser("Sofia", Languages.Greek);
        AddRole(sofia, MembershipRole.Admin);
        Assert.True((await _organizations.SaveOfficeEmailAsync(_athens, "office@athens.example", _eleni.Id)).Succeeded);
        _db.OutgoingEmails.ExecuteDelete();

        (CultureInfo culture, CultureInfo ui) before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = TestCulture.Greek;
        try
        {
            Assert.True((await _organizations.SaveOfficeEmailAsync(_athens, "desk@athens.example", sofia.Id)).Succeeded);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }

        EmailMessage old = Assert.Single(TestEmail.Queued(_db, "office@athens.example"));
        Assert.Equal("Athens Drama School: αυτή η διεύθυνση δεν είναι πλέον το email γραμματείας", old.Subject);
        Assert.Contains("Γεια σας,\n\nΚάποιος από τη διαχείριση της σχολής Athens Drama School άλλαξε το email γραμματείας στο SecretariArt, " +
                        "οπότε οι απαντήσεις στα email της σχολής δεν θα έρχονται πλέον στη διεύθυνση office@athens.example.", old.Body);
        Assert.Contains("Οι απαντήσεις σε αυτό το email δεν διαβάζονται: επικοινωνήστε απευθείας με τη σχολή Athens Drama School.", old.Body);
        Assert.Null(old.ReplyTo);

        // Eleni (English) is told in English, with no Reply-To and the English reply line.
        EmailMessage eleni = Assert.Single(TestEmail.Queued(_db, _eleni.Email));
        Assert.Equal("Athens Drama School: the office email changed", eleni.Subject);
        Assert.Contains("Replies to this email aren't read: check the office email on Athens Drama School's Settings page.", eleni.Body);
        Assert.Null(eleni.ReplyTo);

        // Sofia changed it herself: no alert to her. Another Greek admin would read the Greek reply line.
        EmailContent greek = NotificationService.Compose(NotificationEmails.For(NotificationKind.OfficeEmailChanged)!, School, "Sofia", "x",
            null, null, TestCulture.Greek, [MembershipRole.Admin], []);
        Assert.Equal("Athens Drama School: άλλαξε το email γραμματείας", greek.Subject);
        Assert.Equal("Οι απαντήσεις σε αυτό το email δεν διαβάζονται: ελέγξτε το email γραμματείας στη σελίδα «Ρυθμίσεις» της σχολής Athens Drama School.",
            NotificationEmails.For(NotificationKind.OfficeEmailChanged)!.RepliesNote(School, TestCulture.Greek));
        Assert.Empty(TestEmail.Queued(_db, sofia.Email));
    }

    // Every emailed kind has its Greek words: subject, lead and button, with no key left and no English word.
    [Fact]
    public void EveryEmailedKind_HasGreekWords()
    {
        foreach ((NotificationKind kind, _) in NotificationEmails.Settings)
        {
            NotificationEmail how = NotificationEmails.For(kind)!;
            foreach (string words in new[] { how.Subject(TestCulture.Greek), how.LeadIn(TestCulture.Greek), how.OpenIn(TestCulture.Greek) })
            {
                Assert.Matches(@"\p{IsGreek}", words);
                Assert.Empty(EnglishWords(words));
            }
        }
    }

    // ---- The message as it leaves ----

    // A Greek subject and sender's name survive the .eml (encoded words, read back the same), and a line break in a
    // school's name still can't start another header when the rest of the name is Greek.
    [Fact]
    public async Task AGreekEmail_ReadsBackFromItsEml_AndItsHeadersStayClean()
    {
        var sender = new PickupDirectoryEmailSender(Options.Create(new EmailSettings { PickupDirectory = _folder }),
            new RemovalNoticeTests.TestEnvironment(), TimeProvider.System, NullLogger<PickupDirectoryEmailSender>.Instance);
        const string school = "Δραματική Σχολή\r\nBcc: everyone@example.com";
        EmailContent content = RemovalNotice.For(school, "Giorgos", [MembershipRole.Student], [], 0, owes: false, null).Email(TestCulture.Greek);

        await sender.SendAsync(await TestEmail.Renderer().RenderAsync("giorgos@test.example", content));

        string file = Assert.Single(Directory.GetFiles(_folder, "*.eml"));
        MimeMessage saved = await MimeMessage.LoadAsync(file);
        Assert.Equal("giorgos@test.example", Assert.Single(saved.To.Mailboxes).Address);
        Assert.Empty(saved.Bcc);
        Assert.Empty(saved.Cc);
        Assert.Equal("Δεν έχετε πλέον τον ρόλο «Σπουδαστής» στη σχολή Δραματική Σχολή Bcc: everyone@example.com", saved.Subject);
        MailboxAddress from = Assert.Single(saved.From.Mailboxes);
        // Cleaned to one line, cut to fit an inbox's sender column, then " μέσω SecretariArt".
        Assert.Equal("Δραματική Σχολή Bcc… μέσω SecretariArt", from.Name);
        // Encoded words in the file itself: the headers are plain ASCII, whatever the language.
        string raw = await File.ReadAllTextAsync(file);
        // MimeKit writes the platform's line endings (LF on Linux CI, CRLF on Windows).
        string headers = System.Text.RegularExpressions.Regex.Split(raw, @"\r?\n\r?\n")[0];
        Assert.DoesNotMatch(@"\p{IsGreek}", headers);
        Assert.Contains("=?utf-8?", headers, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Γεια σας,", saved.TextBody!.Split('\n')[0].TrimEnd('\r'));
        Assert.Contains("lang=\"el-GR\"", saved.HtmlBody);
    }
}
