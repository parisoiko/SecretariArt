using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Services;

// Greek step 6 (owner, Q3 A and Q4 A): every bell notice is worded in its reader's own language when it's made, from
// the same action: someone who chose Greek gets Greek, anyone else English, whatever the page of whoever pressed.
// One test per notifying service; the payments, overdue and admin ones live beside their services' tests
// (PaymentServiceTests, OverdueNoticeTests, ScheduleServiceTests). Their emails: GreekEmailsTests (step 7).
public sealed class GreekNoticesTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();   // Tuesday 1 September 2026, 12:00 in Athens
    private readonly ScheduleService _schedule;
    private readonly CourseService _courses;
    private readonly EnrolmentService _enrolments;
    private readonly MembershipService _memberships;
    private readonly OrganizationService _organizations;
    private readonly TimetableDraftService _drafts;

    private readonly int _athens, _patras, _hall, _patrasStudio, _actingA, _balletA;
    private readonly ApplicationUser _eleni, _nikos, _dimitra, _giorgos, _maria;

    public GreekNoticesTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();

        NotificationService notifications = TestEmail.Notifications(_db, _clock);
        var billing = new BillingService(_db, notifications, _clock, TestText.Payments);
        _memberships = new MembershipService(_db, _clock, notifications, billing, TestEmail.Settings(), TestText.Account, TestText.Admin);
        var rules = new RulesService(_db, _clock, TestText.Admin);
        _schedule = new ScheduleService(_db, rules, notifications, _clock, TestText.Schedule);
        _courses = new CourseService(_db, rules, _memberships, notifications, _clock, TestText.Admin);
        _enrolments = new EnrolmentService(_db, _memberships, _clock, notifications, TestText.Admin);
        _organizations = new OrganizationService(_db, new InviteCodeGenerator(), _clock, notifications, TestEmail.Outbox(_db, _clock), TestText.Account, TestText.Admin);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Generation:TimeLimitSeconds"] = "5" }).Build();
        _drafts = new TimetableDraftService(_db, _schedule, notifications, _clock, configuration, new GenerationSlots(configuration), TestText.Schedule);

        // Greek: Dimitra (teaches at Athens, studies at Patras), Giorgos. English: Eleni and Nikos, the admins, and Maria.
        _eleni = AddUser("Eleni", Languages.English);
        _nikos = AddUser("Nikos", null);
        _dimitra = AddUser("Dimitra", Languages.Greek);
        _giorgos = AddUser("Giorgos", Languages.Greek);
        _maria = AddUser("Maria", null);
        _athens = AddOrganization("Athens Drama School");
        _patras = AddOrganization("Patras Dance Studio");
        foreach (int organization in new[] { _athens, _patras })
        {
            Assert.True(rules.SaveAsync(organization, new RulesInput(
                TeachingDays.Monday | TeachingDays.Tuesday | TeachingDays.Wednesday | TeachingDays.Thursday | TeachingDays.Friday,
                new TimeOnly(9, 0), new TimeOnly(21, 0), 15, 45, 180, 1, 3, 15, 6, null, null)).Result.Succeeded);
        }
        AddRole(_eleni, _athens, MembershipRole.Admin);
        AddRole(_nikos, _athens, MembershipRole.Admin);
        AddRole(_dimitra, _athens, MembershipRole.Teacher);
        AddRole(_dimitra, _patras, MembershipRole.Student);
        AddRole(_giorgos, _athens, MembershipRole.Student);
        AddRole(_maria, _athens, MembershipRole.Student);

        _hall = AddRoom(_athens, "Main stage");
        _patrasStudio = AddRoom(_patras, "Studio");
        _actingA = AddGroup(_athens, "Acting I", "A", _dimitra);
        _balletA = AddGroup(_patras, "Ballet", "A", null);
        Enrol(_athens, _giorgos, _actingA);
        Enrol(_athens, _maria, _actingA);
        Enrol(_patras, _dimitra, _balletA);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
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
            Name = name, City = name, ContactEmail = "x@test.example", Status = OrganizationStatus.Active,
            InviteCode = name[..6].ToUpperInvariant(), RequestedById = _eleni.Id,
        };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        return organization.Id;
    }

    private void AddRole(ApplicationUser user, int organizationId, MembershipRole role)
    {
        _db.Memberships.Add(new Membership { UserId = user.Id, OrganizationId = organizationId, Role = role, Status = MembershipStatus.Active });
        _db.SaveChanges();
    }

    private int AddRoom(int organizationId, string name)
    {
        var room = new Classroom { OrganizationId = organizationId, Name = name, Capacity = 30 };
        _db.Classrooms.Add(room);
        _db.SaveChanges();
        return room.Id;
    }

    private int AddGroup(int organizationId, string course, string group, ApplicationUser? teacher)
    {
        var c = new Course
        {
            OrganizationId = organizationId, Name = course, SessionMinutes = 60, SessionsPerWeek = 2, Pricing = CoursePricing.PerClass, Price = 15,
        };
        if (teacher != null)
        {
            c.Teachers.Add(new CourseTeacher { TeacherId = teacher.Id });
        }
        var g = new CourseGroup { OrganizationId = organizationId, Course = c, Name = group, Capacity = 10, TeacherId = teacher?.Id };
        _db.AddRange(c, g);
        _db.SaveChanges();
        return g.Id;
    }

    private void Enrol(int organizationId, ApplicationUser student, int groupId)
    {
        CourseGroup group = _db.CourseGroups.Single(g => g.Id == groupId);
        _db.Enrolments.Add(new Enrolment { OrganizationId = organizationId, StudentId = student.Id, CourseId = group.CourseId, GroupId = groupId });
        _db.SaveChanges();
    }

    private async Task<int> ClassAsync(int organizationId, int groupId, int roomId, DayOfWeek day, int hour)
    {
        ServiceResult created = await _schedule.CreateAsync(organizationId, new SessionInput(groupId, roomId, day, new TimeOnly(hour, 0)));
        Assert.True(created.Succeeded, created.Error);
        Clear();
        return created.CreatedId!.Value;
    }

    // A check-in to the class on a coming date.
    private void CheckIn(ApplicationUser student, int sessionId, DateOnly date)
    {
        ClassSession session = _db.ClassSessions.Include(s => s.Group).Single(s => s.Id == sessionId);
        _db.Bookings.Add(new Booking
        {
            OrganizationId = session.OrganizationId, SessionId = sessionId, CourseId = session.Group!.CourseId, Date = date, StudentId = student.Id,
            BookedAt = _clock.GetUtcNow().UtcDateTime,
        });
        _db.SaveChanges();
    }

    private void Clear()
    {
        _db.OutgoingEmails.ExecuteDelete();
        _db.Notifications.ExecuteDelete();
    }

    private Notification Bell(ApplicationUser person, NotificationKind kind) =>
        Assert.Single(_db.Notifications.AsNoTracking().Where(n => n.UserId == person.Id && n.Kind == kind).ToList());

    private string Text(ApplicationUser person, NotificationKind kind) => Bell(person, kind).Text.Replace((char)0xA0, ' ');

    // In a Greek notice, nothing English is left but the typed names.
    private static void AssertGreekOnly(string text, params string[] typed)
    {
        foreach (string name in typed.OrderByDescending(n => n.Length))
        {
            text = text.Replace(name, " ");
        }
        Assert.Empty(Regex.Matches(text, @"(?<![\p{L}\p{N}])[A-Za-z]{2,}(?![\p{L}\p{N}])").Select(m => m.Value));
    }

    private void AssertLanguages(NotificationKind kind, params (ApplicationUser Person, string Language)[] expected)
    {
        foreach (var (person, language) in expected)
        {
            Assert.Equal(language, Bell(person, kind).Language);
        }
    }

    // ---- The timetable ----

    // The plan's own example: one class moved by an English-speaking admin; Giorgos is told in Greek, Maria (never
    // chose) in English, Dimitra, who teaches it, in Greek. Each names the school as typed.
    [Fact]
    public async Task OneClassMoved_GiorgosReadsGreek_MariaEnglish()
    {
        int session = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);

        Assert.True((await _schedule.UpdateAsync(_athens, session, new SessionInput(_actingA, _hall, DayOfWeek.Wednesday, new TimeOnly(11, 0)))).Succeeded);

        string greek = "Athens Drama School: η ώρα μαθήματος Acting I (τμήμα A) μεταφέρθηκε. Πριν: Δευτέρα 10:00–11:00, στην αίθουσα Main stage. " +
                       "Τώρα: Τετάρτη 11:00–12:00, στην αίθουσα Main stage.";
        Assert.Equal(greek, Text(_giorgos, NotificationKind.ClassChanged));
        Assert.Equal(greek, Text(_dimitra, NotificationKind.ClassChanged));
        Assert.Equal("Athens Drama School: Acting I (group A) moved from Monday 10:00–11:00 in Main stage to Wednesday 11:00–12:00 in Main stage.",
            Text(_maria, NotificationKind.ClassChanged));
        AssertGreekOnly(greek, "Athens Drama School", "Acting I", "Main stage");
        AssertLanguages(NotificationKind.ClassChanged, (_giorgos, Languages.Greek), (_dimitra, Languages.Greek), (_maria, Languages.English));
        // The emails in the same languages (Greek step 7).
        Assert.Matches(@"\p{IsGreek}", Assert.Single(TestEmail.Queued(_db, _giorgos.Email)).Body);
        Assert.Matches(@"\p{IsGreek}", Assert.Single(TestEmail.Queued(_db, _dimitra.Email)).Body);
        Assert.DoesNotMatch(@"\p{IsGreek}", Assert.Single(TestEmail.Queued(_db, _maria.Email)).Body);
    }

    // Dimitra teaches at Athens and studies at Patras: both schools' notices reach her in Greek, each naming only
    // its own school.
    [Fact]
    public async Task Dimitra_HearsFromBothSchools_InGreek()
    {
        await _schedule.CreateAsync(_athens, new SessionInput(_actingA, _hall, DayOfWeek.Monday, new TimeOnly(10, 0)));
        await _schedule.CreateAsync(_patras, new SessionInput(_balletA, _patrasStudio, DayOfWeek.Tuesday, new TimeOnly(18, 0)));

        List<Notification> hers = _db.Notifications.AsNoTracking().Where(n => n.UserId == _dimitra.Id).OrderBy(n => n.Id).ToList();
        Assert.Equal(
        [
            "Athens Drama School: νέα ώρα μαθήματος: Acting I (τμήμα A), Δευτέρα 10:00–11:00, στην αίθουσα Main stage.",
            "Patras Dance Studio: νέα ώρα μαθήματος: Ballet (τμήμα A), Τρίτη 18:00–19:00, στην αίθουσα Studio.",
        ], hers.Select(n => n.Text));
        Assert.All(hers, n => Assert.Equal(Languages.Greek, n.Language));
        Assert.DoesNotContain("Patras", hers[0].Text);
        Assert.DoesNotContain("Athens", hers[1].Text);
    }

    // A class moved with check-ins on it: each student's cancelled check-in in their own language, and the reason too.
    [Fact]
    public async Task CancelledCheckIns_AreInEachStudentsLanguage()
    {
        int session = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        CheckIn(_giorgos, session, new DateOnly(2026, 9, 7));
        CheckIn(_maria, session, new DateOnly(2026, 9, 7));
        CheckIn(_maria, session, new DateOnly(2026, 9, 14));

        Assert.True((await _schedule.UpdateAsync(_athens, session, new SessionInput(_actingA, _hall, DayOfWeek.Wednesday, new TimeOnly(11, 0)))).Succeeded);

        string greek = Text(_giorgos, NotificationKind.CheckInCancelled);
        Assert.Equal("Athens Drama School: επειδή η ώρα μαθήματος μεταφέρθηκε (Τετάρτη 11:00–12:00), ακυρώθηκε η δήλωση παρουσίας σας: " +
                     "Acting I (Δευτέρα 7 Σεπτεμβρίου, 10:00). Δεν θα χρεωθείτε γι' αυτήν· μπορείτε να δηλώσετε παρουσία σε άλλη ώρα μαθήματος στο Πρόγραμμα.",
            greek);
        AssertGreekOnly(greek, "Athens Drama School", "Acting I");
        Assert.Equal("Athens Drama School: your 2 check-ins to Acting I on Monday 7 September at 10:00 and Acting I on Monday 14 September at 10:00 " +
                     "were cancelled because the class moved to Wednesday 11:00–12:00. You won't be billed for them: check in to other classes on your Schedule.",
            Text(_maria, NotificationKind.CheckInCancelled));
    }

    // Saved as it was: nothing to tell anyone, and the answer says so.
    [Fact]
    public async Task AClassSavedUnchanged_TellsNobody()
    {
        int session = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        CheckIn(_giorgos, session, new DateOnly(2026, 9, 7));

        ServiceResult saved = await _schedule.UpdateAsync(_athens, session, new SessionInput(_actingA, _hall, DayOfWeek.Monday, new TimeOnly(10, 0)));

        Assert.True(saved.Succeeded, saved.Error);
        Assert.Equal(ResourceText.Get<ScheduleText>("Session.Unchanged", TestCulture.English), saved.Message);
        Assert.Empty(_db.Notifications);
        Assert.Single(_db.Bookings.Where(b => b.CancelledAt == null));
    }

    // Only the room changes: everyone is told, but the check-ins stand (the class is still at the same time).
    [Fact]
    public async Task OnlyTheRoomChanged_TellsEveryone_AndKeepsTheCheckIns()
    {
        int session = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        CheckIn(_giorgos, session, new DateOnly(2026, 9, 7));
        int studio = AddRoom(_athens, "Studio A");

        ServiceResult moved = await _schedule.UpdateAsync(_athens, session, new SessionInput(_actingA, studio, DayOfWeek.Monday, new TimeOnly(10, 0)));

        Assert.True(moved.Succeeded, moved.Error);
        Assert.NotEqual(ResourceText.Get<ScheduleText>("Session.Unchanged", TestCulture.English), moved.Message);
        Assert.Equal(studio, _db.ClassSessions.AsNoTracking().Single(s => s.Id == session).ClassroomId);
        Assert.StartsWith("Athens Drama School: η ώρα μαθήματος Acting I (τμήμα A) μεταφέρθηκε.", Text(_giorgos, NotificationKind.ClassChanged));
        Assert.Equal("Athens Drama School: Acting I (group A) moved from Monday 10:00–11:00 in Main stage to Monday 10:00–11:00 in Studio A.",
            Text(_maria, NotificationKind.ClassChanged));
        Assert.Empty(_db.Notifications.Where(n => n.Kind == NotificationKind.CheckInCancelled));
        Assert.Single(_db.Bookings.Where(b => b.CancelledAt == null));
    }

    // Several cancelled at once, in Greek: the count and the list, then the ending.
    [Fact]
    public async Task SeveralCancelledCheckIns_ReadInGreek()
    {
        int session = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        foreach (int day in new[] { 7, 14, 21, 28 })
        {
            CheckIn(_giorgos, session, new DateOnly(2026, 9, day));
        }

        Assert.True((await _schedule.DeleteAsync(_athens, session)).Succeeded);

        Assert.Equal("Athens Drama School: επειδή η ώρα μαθήματος βγήκε από το ωρολόγιο πρόγραμμα, ακυρώθηκαν οι 4 δηλώσεις παρουσίας σας: " +
                     "Acting I (Δευτέρα 7 Σεπτεμβρίου, 10:00), Acting I (Δευτέρα 14 Σεπτεμβρίου, 10:00), Acting I (Δευτέρα 21 Σεπτεμβρίου, 10:00) και ακόμη 1. " +
                     "Δεν θα χρεωθείτε γι' αυτές· μπορείτε να δηλώσετε παρουσία σε άλλες ώρες μαθήματος στο Πρόγραμμα.",
            Text(_giorgos, NotificationKind.CheckInCancelled));
        Assert.Equal("Athens Drama School: η ώρα μαθήματος Acting I (τμήμα A), Δευτέρα 10:00–11:00, βγήκε από το ωρολόγιο πρόγραμμα.",
            Text(_giorgos, NotificationKind.ClassChanged));
    }

    // A course cancelled, a group closed, a student moved out of a group: the notice and the check-ins' reason in Greek.
    [Fact]
    public async Task CoursesGroupsAndEnrolments_TellEachPersonInTheirLanguage()
    {
        int session = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        CheckIn(_giorgos, session, new DateOnly(2026, 9, 7));
        int enrolment = _db.Enrolments.Single(e => e.StudentId == _giorgos.Id && e.GroupId == _actingA).Id;

        Assert.True((await _enrolments.UnenrolAsync(_athens, enrolment)).Succeeded);
        Assert.StartsWith("Athens Drama School: επειδή η εγγραφή σας στο μάθημα Acting I έληξε, ακυρώθηκε η δήλωση παρουσίας σας:",
            Text(_giorgos, NotificationKind.CheckInCancelled));
        Clear();

        Assert.True((await _courses.DeleteGroupAsync(_athens, _actingA)).Succeeded);
        Assert.Equal("Athens Drama School: το τμήμα A του μαθήματος Acting I έκλεισε και οι ώρες μαθήματός του βγήκαν από το ωρολόγιο πρόγραμμα.",
            Text(_dimitra, NotificationKind.ClassChanged));
        Assert.Equal("Athens Drama School: group A of Acting I has been closed; its classes are off the timetable.", Text(_maria, NotificationKind.ClassChanged));

        int voice = AddGroup(_athens, "Voice", "A", _dimitra);
        Enrol(_athens, _giorgos, voice);
        await ClassAsync(_athens, voice, _hall, DayOfWeek.Friday, 10);
        int course = _db.CourseGroups.Single(g => g.Id == voice).CourseId;
        Assert.True((await _courses.DeleteAsync(_athens, course)).Succeeded);
        Assert.Equal("Athens Drama School: το μάθημα Voice ακυρώθηκε και οι ώρες μαθήματός του βγήκαν από το ωρολόγιο πρόγραμμα.",
            Text(_giorgos, NotificationKind.ClassChanged));
    }

    // A group's teacher changed: the new one is told in Greek, the one who stops in English.
    [Fact]
    public async Task ATeacherChange_TellsEachTeacherInTheirLanguage()
    {
        AddRole(_maria, _athens, MembershipRole.Teacher);
        _db.CourseTeachers.Add(new CourseTeacher { CourseId = _db.CourseGroups.Single(g => g.Id == _actingA).CourseId, TeacherId = _maria.Id });
        _db.Enrolments.Where(e => e.StudentId == _maria.Id).ExecuteDelete();
        _db.SaveChanges();
        await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);

        Assert.True((await _courses.UpdateGroupAsync(_athens, _actingA, new GroupInput("A", 10, _maria.Id))).Succeeded);
        Assert.Equal("Athens Drama School: you now teach Acting I (group A). It's in your Schedule.", Text(_maria, NotificationKind.TeachingChanged));
        Assert.Equal("Athens Drama School: δεν σας έχει πλέον ανατεθεί η διδασκαλία: Acting I (τμήμα A).", Text(_dimitra, NotificationKind.TeachingChanged));
    }

    // The timetable used from a draft: one notice each, listing their classes in their own language.
    [Fact]
    public async Task ATimetableUsedFromADraft_ListsEachPersonsClassesInTheirLanguage()
    {
        _db.ScheduleDrafts.Add(new ScheduleDraft
        {
            OrganizationId = _athens, Mode = GenerationMode.StartOver, CreatedById = _eleni.Id, CreatedAt = _clock.GetUtcNow().UtcDateTime,
            Sessions =
            [
                new DraftSession
                {
                    GroupId = _actingA, ClassroomId = _hall, Day = DayOfWeek.Monday, Starts = new TimeOnly(10, 0), Ends = new TimeOnly(11, 0),
                    GroupLabel = "Acting I · A",
                },
                new DraftSession
                {
                    GroupId = _actingA, ClassroomId = _hall, Day = DayOfWeek.Thursday, Starts = new TimeOnly(10, 0), Ends = new TimeOnly(11, 0),
                    GroupLabel = "Acting I · A",
                },
            ],
        });
        _db.SaveChanges();

        ServiceResult used = await _drafts.UseAsync(_athens);

        Assert.True(used.Succeeded, used.Error);
        string greek = Text(_giorgos, NotificationKind.ClassChanged);
        Assert.Equal("Athens Drama School: το ωρολόγιο πρόγραμμα είναι έτοιμο. Οι ώρες μαθήματός σας: Acting I (τμήμα A), Δευτέρα 10:00–11:00, " +
                     "στην αίθουσα Main stage· Acting I (τμήμα A), Πέμπτη 10:00–11:00, στην αίθουσα Main stage.", greek);
        AssertGreekOnly(greek, "Athens Drama School", "Acting I", "Main stage");
        Assert.Equal("Athens Drama School: the timetable is ready. Your classes: Acting I (group A) Monday 10:00–11:00 in Main stage; " +
                     "Acting I (group A) Thursday 10:00–11:00 in Main stage.", Text(_maria, NotificationKind.ClassChanged));
    }

    // ---- Membership and the organisation ----

    // A join approved, and an admin removed by another: the person in Greek; the other admins each in their own.
    [Fact]
    public async Task MembershipNotices_AreInEachPersonsLanguage()
    {
        ApplicationUser asking = AddUser("Katerina", Languages.Greek);
        var request = new Membership { UserId = asking.Id, OrganizationId = _athens, Role = MembershipRole.Teacher, Status = MembershipStatus.Pending };
        _db.Memberships.Add(request);
        _db.SaveChanges();

        Assert.True((await _memberships.ApproveAsync(_athens, request.Id, _eleni.Id)).Succeeded);
        Assert.Equal("Athens Drama School: το αίτημα ένταξής σας ως «Εκπαιδευτικός» εγκρίθηκε. Είστε πλέον μέλος εδώ.",
            Text(asking, NotificationKind.JoinApproved));

        // Dimitra becomes an admin, then Eleni removes her as admin and teacher: Dimitra hears in Greek, Nikos in English.
        Assert.True((await _memberships.MakeAdminAsync(_athens, _dimitra.Id, _eleni.Id)).Succeeded);
        Assert.Equal("Athens Drama School: Eleni Test made Dimitra Test an admin.", Text(_nikos, NotificationKind.AdminNotice));
        Clear();
        ApplicationUser greekAdmin = AddUser("Sofia", Languages.Greek);
        AddRole(greekAdmin, _athens, MembershipRole.Admin);
        ServiceResult removed = await _memberships.RemoveAsync(_athens, _dimitra.Id, [MembershipRole.Admin, MembershipRole.Teacher], _eleni.Id);
        Assert.True(removed.Succeeded, removed.Error);

        Assert.Equal("Athens Drama School: δεν έχετε πλέον τους ρόλους «Διαχειριστής» και «Εκπαιδευτικός» εδώ. " +
                     "Δεν σας έχει πλέον ανατεθεί η διδασκαλία: Acting I (τμήμα A).", Text(_dimitra, NotificationKind.Removed));
        Assert.Equal("Athens Drama School: Eleni Test removed Dimitra Test as an admin and teacher. 1 group has no teacher now.",
            Text(_nikos, NotificationKind.AdminNotice));
        string greek = Text(greekAdmin, NotificationKind.AdminNotice);
        Assert.Equal("Athens Drama School: Dimitra Test: οι ρόλοι «Διαχειριστής» και «Εκπαιδευτικός» αφαιρέθηκαν. Τους αφαίρεσε: Eleni Test. " +
                     "1 τμήμα είναι πλέον χωρίς ανάθεση διδασκαλίας.", greek);
        AssertGreekOnly(greek, "Athens Drama School", "Dimitra Test", "Eleni Test");
        // Her removal email in Greek too (step 7).
        Assert.Contains(TestEmail.Queued(_db, _dimitra.Email),
            e => e.Subject == "Δεν έχετε πλέον τους ρόλους «Διαχειριστής» και «Εκπαιδευτικός» στη σχολή Athens Drama School");
    }

    // A reason as long as the form allows: the bell is cut to its column, the email (no column) carries it whole.
    [Fact]
    public async Task ALongReason_IsCutOnTheBell_ButWholeInTheEmail()
    {
        ApplicationUser asking = AddUser("Katerina", Languages.Greek);
        var request = new Membership { UserId = asking.Id, OrganizationId = _athens, Role = MembershipRole.Student, Status = MembershipStatus.Pending };
        _db.Memberships.Add(request);
        _db.SaveChanges();
        string reason = string.Concat(Enumerable.Repeat("All places are taken. ", 30))[..(RejectionReasons.MaxLength - 1)].Trim() + "!";

        Assert.True((await _memberships.RejectAsync(_athens, request.Id, reason, _eleni.Id)).Succeeded);

        // QA L10: cut between two words, inside the quote, which still closes.
        Notification bell = Bell(asking, NotificationKind.JoinTurnedDown);
        Assert.True(bell.Text.Length <= TextLimits.Long);
        Assert.EndsWith("…»", bell.Text);
        string quoted = bell.Text[(bell.Text.LastIndexOf('«') + 1)..^2];
        Assert.StartsWith(quoted + " ", reason);
        Assert.Contains(reason, Assert.Single(TestEmail.Queued(_db, asking.Email)).Body);
    }

    // Removing oneself: the other admins hear it in their language, without a gendered word in Greek.
    [Fact]
    public async Task AnAdminRemovingThemselves_IsAnnouncedInEachAdminsLanguage()
    {
        ApplicationUser greekAdmin = AddUser("Sofia", Languages.Greek);
        AddRole(greekAdmin, _athens, MembershipRole.Admin);

        Assert.True((await _memberships.RemoveAsync(_athens, _nikos.Id, [MembershipRole.Admin], _nikos.Id)).Succeeded);

        Assert.Equal("Athens Drama School: Nikos Test: ο ρόλος «Διαχειριστής» αφαιρέθηκε από το ίδιο το άτομο.", Text(greekAdmin, NotificationKind.AdminNotice));
        Assert.Equal("Athens Drama School: Nikos Test removed themselves as an admin.", Text(_eleni, NotificationKind.AdminNotice));
    }

    // The platform's decisions reach the requester in their language; the reason stays as typed.
    [Fact]
    public async Task OrganisationDecisions_AreInTheRequestersLanguage()
    {
        int approved = AddPendingOrganization("Lyceum of Arts", _giorgos);
        int turnedDown = AddPendingOrganization("Studio Nine", _giorgos);
        int english = AddPendingOrganization("Rehearsal Rooms", _maria);

        Assert.True((await _organizations.ApproveAsync(approved)).Succeeded);
        Assert.True((await _organizations.RejectAsync(turnedDown, "Not a school.")).Succeeded);
        Assert.True((await _organizations.RejectAsync(english, "Not a school.")).Succeeded);

        Assert.Equal("Lyceum of Arts: ο οργανισμός σας εγκρίθηκε και έχετε δικαιώματα διαχείρισης. Για να προσκαλέσετε εκπαιδευτικούς και σπουδαστές, " +
                     "μοιραστείτε τον κωδικό πρόσκλησης από τη σελίδα «Μέλη».", Text(_giorgos, NotificationKind.OrganizationApproved));
        Assert.Equal("Studio Nine: το αίτημα καταχώρισης του οργανισμού απορρίφθηκε. Η αιτιολογία: «Not a school.»",
            Text(_giorgos, NotificationKind.OrganizationTurnedDown));
        Assert.Equal("Rehearsal Rooms: your request to register this organisation was turned down. The reason given: “Not a school.”",
            Text(_maria, NotificationKind.OrganizationTurnedDown));
    }

    private int AddPendingOrganization(string name, ApplicationUser requester)
    {
        var organization = new Organization
        {
            Name = name, City = "Athens", ContactEmail = "x@test.example", Status = OrganizationStatus.Pending,
            InviteCode = null, RequestedById = requester.Id, RequestedAt = _clock.GetUtcNow().UtcDateTime,
        };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        return organization.Id;
    }

    // The office email changed: each other admin in their own language.
    [Fact]
    public async Task AnOfficeEmailChange_IsAnnouncedInEachAdminsLanguage()
    {
        ApplicationUser greekAdmin = AddUser("Sofia", Languages.Greek);
        AddRole(greekAdmin, _athens, MembershipRole.Admin);

        Assert.True((await _organizations.SaveOfficeEmailAsync(_athens, "office@athens.example", _eleni.Id)).Succeeded);
        Assert.True((await _organizations.SaveOfficeEmailAsync(_athens, "desk@athens.example", _eleni.Id)).Succeeded);
        Assert.True((await _organizations.SaveOfficeEmailAsync(_athens, null, _eleni.Id)).Succeeded);

        List<string> greek = _db.Notifications.AsNoTracking().Where(n => n.UserId == greekAdmin.Id).OrderBy(n => n.Id).Select(n => n.Text).ToList();
        Assert.Equal(
        [
            "Athens Drama School: το email γραμματείας ορίστηκε σε office@athens.example. Το όρισε: Eleni Test.",
            "Athens Drama School: το email γραμματείας άλλαξε από office@athens.example σε desk@athens.example. Το άλλαξε: Eleni Test.",
            "Athens Drama School: το email γραμματείας (desk@athens.example) αφαιρέθηκε· οι απαντήσεις στα email της σχολής δεν διαβάζονται πλέον. " +
            "Το αφαίρεσε: Eleni Test.",
        ], greek);
        Assert.Contains("Athens Drama School: Eleni Test set the office email to office@athens.example.",
            _db.Notifications.AsNoTracking().Where(n => n.UserId == _nikos.Id).Select(n => n.Text).ToList());
    }

    // ---- Every notice key ----

    // Every Notice.* key in both languages: Greek in the Greek, and the same placeholders (GreekResourcesTests checks
    // those for every key; this checks each notice reads as Greek, a sentence a person gets).
    [Fact]
    public void EveryNoticeKey_IsWordedInGreek()
    {
        var english = new System.Resources.ResourceManager(typeof(NotificationsText));
        var keys = english.GetResourceSet(TestCulture.English, true, true)!.Cast<System.Collections.DictionaryEntry>()
            .Select(e => (string)e.Key).Where(k => k.StartsWith("Notice.", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(keys);
        foreach (string key in keys.Where(k => k is not ("Notice.Draft.End" or "Notice.CheckIn.Class")))
        {
            string greek = ResourceText.Get<NotificationsText>(key, TestCulture.Greek);
            Assert.True(Regex.IsMatch(greek, @"\p{IsGreek}"), $"{key}: no Greek ({greek})");
        }
    }
}
