using System.Text;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using IcalCalendar = Ical.Net.Calendar;

namespace SecretariArt.Tests.Services;

// Calendar milestone, step 1: one person's classes as an iCalendar file (CalendarService), read back with Ical.Net, an
// independent reader, which also expands the weekly series into dates. Modelled on the demo: at Athens, Dimitra
// teaches Acting group A (Tuesdays 18:00–20:00, Studio 1) which Giorgos takes; at Patras she takes Ballet (Tuesdays
// 18:00, the clash) and checks in to Contemporary (per class, Thursdays 19:00), taught by Elena. The clock starts on
// Tuesday 1 September 2026, 12:00 in Athens; Athens' term runs 14 September 2026 to 29 January 2027, Patras has none.
public sealed class CalendarServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly CalendarService _calendars;

    private readonly ApplicationUser _eleni, _dimitra, _giorgos, _elena;
    private readonly int _athens, _patras;
    private readonly ClassSession _acting, _ballet, _contemporary;
    private readonly OrganizationRules _athensRules;

    private static readonly DateOnly Today = new(2026, 9, 1);

    public CalendarServiceTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
        var notifications = TestEmail.Notifications(_db, _clock);
        var schedule = new ScheduleService(_db, new RulesService(_db, _clock, TestText.Admin), notifications, _clock, TestText.Schedule);
        _calendars = new CalendarService(_db, schedule, _clock, TestEmail.Settings());

        _eleni = AddUser("Eleni", "Papadopoulou", Languages.English);
        _dimitra = AddUser("Dimitra", "Georgiou", Languages.Greek);
        _giorgos = AddUser("Giorgos", "Nikolaou", Languages.Greek);
        _elena = AddUser("Elena", "Markou", Languages.English);
        _athens = AddOrganization("Athens Drama School");
        _patras = AddOrganization("Patras Dance Studio");
        Member(_eleni, _athens, MembershipRole.Admin);
        Member(_dimitra, _athens, MembershipRole.Teacher);
        Member(_giorgos, _athens, MembershipRole.Student);
        Member(_dimitra, _patras, MembershipRole.Student);
        Member(_elena, _patras, MembershipRole.Teacher);

        _athensRules = new OrganizationRules { OrganizationId = _athens, TermStarts = new DateOnly(2026, 9, 14), TermEnds = new DateOnly(2027, 1, 29) };
        _db.OrganizationRules.Add(_athensRules);
        _db.SaveChanges();

        _acting = Class(Group(_athens, "Acting", _dimitra, CoursePricing.Monthly), Room(_athens, "Studio 1"), DayOfWeek.Tuesday, 18, 120);
        _ballet = Class(Group(_patras, "Ballet", _elena, CoursePricing.Monthly), Room(_patras, "Barre"), DayOfWeek.Tuesday, 18, 90);
        _contemporary = Class(Group(_patras, "Contemporary", _elena, CoursePricing.PerClass), Room(_patras, "Hall"), DayOfWeek.Thursday, 19, 60);
        Enrol(_giorgos, _acting);
        Enrol(_dimitra, _ballet);
        Enrol(_dimitra, _contemporary);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    // ---- Setup helpers ----

    private ApplicationUser AddUser(string first, string last, string language)
    {
        var user = new ApplicationUser
        {
            EmailConfirmed = true, UserName = $"{first.ToLowerInvariant()}@test.example", Email = $"{first.ToLowerInvariant()}@test.example",
            FirstName = first, LastName = last, Language = language,
        };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private int AddOrganization(string name)
    {
        var organization = new Organization
        {
            Name = name, City = "Athens", ContactEmail = "office@test.example", Status = OrganizationStatus.Active, InviteCode = $"CODE{name.Length}{name[0]}", RequestedById = _eleni.Id,
        };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        return organization.Id;
    }

    private void Member(ApplicationUser user, int organizationId, MembershipRole role)
    {
        _db.Memberships.Add(new Membership { UserId = user.Id, OrganizationId = organizationId, Role = role, Status = MembershipStatus.Active });
        _db.SaveChanges();
    }

    private CourseGroup Group(int organizationId, string course, ApplicationUser teacher, CoursePricing pricing)
    {
        var group = new CourseGroup
        {
            OrganizationId = organizationId, Name = "A", Capacity = 10, TeacherId = teacher.Id,
            Course = new Course
            {
                OrganizationId = organizationId, Name = course, SessionMinutes = 60, SessionsPerWeek = 1, Pricing = pricing, Price = 20,
                Teachers = [new CourseTeacher { TeacherId = teacher.Id }],
            },
        };
        _db.CourseGroups.Add(group);
        _db.SaveChanges();
        return group;
    }

    private Classroom Room(int organizationId, string name)
    {
        var room = new Classroom { OrganizationId = organizationId, Name = name, Capacity = 20 };
        _db.Classrooms.Add(room);
        _db.SaveChanges();
        return room;
    }

    private ClassSession Class(CourseGroup group, Classroom room, DayOfWeek day, int hour, int minutes)
    {
        var session = new ClassSession
        {
            OrganizationId = group.OrganizationId, GroupId = group.Id, ClassroomId = room.Id, Day = day,
            Starts = new TimeOnly(hour, 0), Ends = new TimeOnly(hour, 0).AddMinutes(minutes), UpdatedAt = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc),
        };
        _db.ClassSessions.Add(session);
        _db.SaveChanges();
        return session;
    }

    private void Enrol(ApplicationUser student, ClassSession session)
    {
        CourseGroup group = _db.CourseGroups.Single(g => g.Id == session.GroupId);
        _db.Enrolments.Add(new Enrolment { OrganizationId = session.OrganizationId, StudentId = student.Id, CourseId = group.CourseId, GroupId = group.Id });
        _db.SaveChanges();
    }

    private Booking CheckIn(ApplicationUser student, ClassSession session, DateOnly date, bool cancelled = false)
    {
        int courseId = _db.CourseGroups.Single(g => g.Id == session.GroupId).CourseId;
        var booking = new Booking
        {
            OrganizationId = session.OrganizationId, SessionId = session.Id, CourseId = courseId, Date = date, StudentId = student.Id,
            BookedAt = new DateTime(2026, 8, 30, 9, 0, 0, DateTimeKind.Utc), CancelledAt = cancelled ? new DateTime(2026, 8, 31, 9, 0, 0, DateTimeKind.Utc) : null,
        };
        _db.Bookings.Add(booking);
        _db.SaveChanges();
        return booking;
    }

    private async Task<(string Text, IcalCalendar Calendar)> BuildAsync(ApplicationUser user)
    {
        string text = await _calendars.BuildAsync(user.Id);
        IcalCalendar calendar = IcalCalendar.Load(text)!;
        Assert.NotNull(calendar);
        return (text, calendar);
    }

    private static CalendarEvent Event(IcalCalendar calendar, string summary) => Assert.Single(calendar.Events, e => e.Summary == summary);

    // The dates a calendar app shows for this event: Ical.Net expands its recurrence, in the school's time zone.
    private static List<DateOnly> Dates(CalendarEvent calendarEvent) =>
        calendarEvent.GetOccurrences().Select(o => DateOnly.FromDateTime(o.Period.StartTime.Value)).ToList();

    // Every date in from..to on this day of the week that the term counts: what BookingService and the timetable
    // mean by "every week of the term", worked out here by hand.
    private static List<DateOnly> Weekly(DayOfWeek day, DateOnly from, DateOnly to, OrganizationRules? rules)
    {
        var dates = new List<DateOnly>();
        for (DateOnly date = from; date <= to; date = date.AddDays(1))
        {
            if (date.DayOfWeek == day && rules.InTerm(date))
            {
                dates.Add(date);
            }
        }
        return dates;
    }

    private void SetDay(DateOnly day) => _clock.Advance(day.ToDateTime(new TimeOnly(9, 0)) - _clock.GetUtcNow().UtcDateTime);

    // ---- The writer ----

    [Fact]
    public void Text_IsEscaped_AndControlCharactersDropped()
    {
        Assert.Equal(@"Voice\, Breath\; Body \\ Mind\nStudio 2", ICalWriter.Escape("Voice, Breath; Body \\ Mind\r\nStudio 2"));
        Assert.Equal("Bellsand", ICalWriter.Escape("Bells\u0007and\u0000"));
        Assert.Equal("a b", ICalWriter.Escape("a\tb"));
        Assert.Equal("ab", ICalWriter.Escape("a\u001Bb"));
        // Invisible format characters and Unicode line separators: a right-to-left override, a zero-width space, a line
        // and a paragraph separator.
        Assert.Equal("Studio 2 cba", ICalWriter.Escape("Studio\u200B 2 \u202Ecba\u2028\u2029"));
    }

    [Fact]
    public void LongLines_AreFoldedAt75Octets_NeverInsideALetter_WithCrlf()
    {
        // Greek letters are two bytes in UTF-8, emoji four: a fold at 75 bytes would land inside one if it counted characters.
        string summary = "Υποκριτική και Φωνή για προχωρημένους · Τμήμα Α 🎭 " + string.Concat(Enumerable.Repeat("Χορός ", 20));
        string text = new ICalWriter().Text("SUMMARY", summary).Property("DESCRIPTION", new string('x', 200)).ToString();

        Assert.EndsWith("\r\n", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        string[] lines = text[..^2].Split("\r\n");
        Assert.True(lines.Length > 4);
        Assert.All(lines, line =>
        {
            byte[] bytes = Encoding.UTF8.GetBytes(line);
            Assert.True(bytes.Length <= ICalWriter.LineOctets, $"{bytes.Length} octets: {line}");
            // A letter cut in two would not come back the same from its bytes (a lone half becomes U+FFFD).
            Assert.Equal(line, Encoding.UTF8.GetString(bytes));
        });
        Assert.All(lines.Skip(1).Where(l => !l.StartsWith("DESCRIPTION:")), line => Assert.StartsWith(" ", line));
        // Unfolded (RFC 5545 3.1: remove each CRLF and the space after it), it's the line as written.
        string unfolded = text[..^2].Replace("\r\n ", "");
        Assert.Equal($"SUMMARY:{summary}\r\nDESCRIPTION:{new string('x', 200)}", unfolded);
        // Folded at exactly 75 octets where it can be: the first line of the plain description is full.
        Assert.Equal(ICalWriter.LineOctets, lines.Single(l => l.StartsWith("DESCRIPTION:")).Length);
    }

    [Fact]
    public async Task UntilIsInUtc_AndAClassKeepsItsHour_AcrossTheOctoberClockChange()
    {
        // Term ends Friday 30 October, after the clocks go back on Sunday 25 October: the last Tuesday is the 27th, 18:00
        // in Athens, which is 16:00 UTC in winter (EET, +2), not 15:00 as in summer.
        _athensRules.TermEnds = new DateOnly(2026, 10, 30);
        _db.SaveChanges();

        (string text, IcalCalendar calendar) = await BuildAsync(_giorgos);

        Assert.Contains("RRULE:FREQ=WEEKLY;UNTIL=20261027T160000Z", text);
        Assert.Contains("DTSTART;TZID=Europe/Athens:20260915T180000", text);
        Assert.Contains("BEGIN:VTIMEZONE", text);
        CalendarEvent acting = Event(calendar, "Acting · A");
        var occurrences = acting.GetOccurrences().ToList();
        Assert.Equal(new DateOnly(2026, 10, 27), DateOnly.FromDateTime(occurrences[^1].Period.StartTime.Value));
        // 18:00 at the school every week, summer time and winter time alike: 15:00 UTC in September, 16:00 UTC after the change.
        Assert.All(occurrences, o => Assert.Equal(new TimeOnly(18, 0), TimeOnly.FromDateTime(o.Period.StartTime.Value)));
        Assert.Equal(15, occurrences[0].Period.StartTime.AsUtc.Hour);
        Assert.Equal(16, occurrences[^1].Period.StartTime.AsUtc.Hour);

        // A term ending before the change: UNTIL is in summer time, 15:00 UTC.
        _athensRules.TermEnds = new DateOnly(2026, 10, 21);
        _db.SaveChanges();
        Assert.Contains("RRULE:FREQ=WEEKLY;UNTIL=20261020T150000Z", await _calendars.BuildAsync(_giorgos.Id));
    }

    // ---- Term edges ----

    [Fact]
    public async Task AWeeklyClass_RunsEveryWeekOfTheTerm_FromItsFirstDay_ToItsLast()
    {
        // The term starts on 14 September, two weeks from today, and ends on 29 January.
        (_, IcalCalendar calendar) = await BuildAsync(_giorgos);

        List<DateOnly> dates = Dates(Event(calendar, "Acting · A"));
        Assert.Equal(Weekly(DayOfWeek.Tuesday, Today, new DateOnly(2027, 1, 31), _athensRules), dates);
        Assert.Equal(new DateOnly(2026, 9, 15), dates[0]);
        Assert.Equal(new DateOnly(2027, 1, 26), dates[^1]);
    }

    [Fact]
    public async Task ATermUnderway_ShowsTheLastFourWeeks_NotItsWholePast()
    {
        // Mid-November, the term started in September: the series starts four weeks back.
        SetDay(new DateOnly(2026, 11, 18));

        (_, IcalCalendar calendar) = await BuildAsync(_giorgos);

        List<DateOnly> dates = Dates(Event(calendar, "Acting · A"));
        Assert.Equal(new DateOnly(2026, 10, 27), dates[0]);
        Assert.Equal(Weekly(DayOfWeek.Tuesday, new DateOnly(2026, 10, 21), new DateOnly(2027, 1, 31), _athensRules), dates);
    }

    [Fact]
    public async Task ATermStartingNextMonth_StartsOnItsFirstDay()
    {
        _athensRules.TermStarts = new DateOnly(2026, 10, 1);
        _db.SaveChanges();

        (_, IcalCalendar calendar) = await BuildAsync(_giorgos);

        Assert.Equal(new DateOnly(2026, 10, 6), Dates(Event(calendar, "Acting · A"))[0]);
    }

    [Fact]
    public async Task AnAllYearSchool_RunsFromFourWeeksBack_To26WeeksAhead()
    {
        // Patras has no term: Dimitra's ballet runs from four weeks back to 26 weeks from today, and moves on.
        (_, IcalCalendar calendar) = await BuildAsync(_dimitra);

        List<DateOnly> dates = Dates(Event(calendar, "Ballet · A"));
        Assert.Equal(Weekly(DayOfWeek.Tuesday, Today.AddDays(-28), Today.AddDays(26 * 7), null), dates);
        Assert.Equal(new DateOnly(2026, 8, 4), dates[0]);
        Assert.Equal(new DateOnly(2027, 3, 2), dates[^1]);

        SetDay(new DateOnly(2026, 12, 1));
        (_, IcalCalendar later) = await BuildAsync(_dimitra);
        Assert.Equal(new DateOnly(2027, 6, 1), Dates(Event(later, "Ballet · A"))[^1]);
    }

    [Fact]
    public async Task ATermThatIsOver_HasNoClasses()
    {
        SetDay(new DateOnly(2027, 3, 1));

        (_, IcalCalendar calendar) = await BuildAsync(_giorgos);

        Assert.Empty(calendar.Events);
    }

    // ---- Whose classes ----

    [Fact]
    public async Task Dimitra_GetsBothSchools_TeachingMarked_EachNamingItsSchool()
    {
        (string text, IcalCalendar calendar) = await BuildAsync(_dimitra);

        // She reads Greek: her Athens class is teaching, «Διδασκαλία: …»; course and group names stay as typed.
        CalendarEvent teaching = Event(calendar, "Διδασκαλία: Acting · A");
        Assert.Equal("Studio 1, Athens Drama School", teaching.Location);
        Assert.StartsWith("Athens Drama School\n", teaching.Description);
        Assert.Equal($"class-{_acting.Id}@secretariart", teaching.Uid);
        CalendarEvent ballet = Event(calendar, "Ballet · A");
        Assert.Equal("Barre, Patras Dance Studio", ballet.Location);
        Assert.Equal("Το πρόγραμμά σας: https://secretariart.test/schedule", ballet.Description!.Split('\n')[1]);
        // Contemporary is per class: no weekly event for a student who hasn't checked in.
        Assert.DoesNotContain(calendar.Events, e => e.Summary!.Contains("Contemporary"));
        Assert.Equal(2, calendar.Events.Count);
        Assert.Contains("X-WR-CALNAME:SecretariArt: Τα μαθήματά μου", text);
    }

    [Fact]
    public async Task AClassSomeoneTeachesAndTakes_IsThereOnce_AsTeaching()
    {
        Member(_dimitra, _athens, MembershipRole.Student);
        Enrol(_dimitra, _acting);

        (_, IcalCalendar calendar) = await BuildAsync(_dimitra);

        Assert.Single(calendar.Events, e => e.Uid == $"class-{_acting.Id}@secretariart");
        Event(calendar, "Διδασκαλία: Acting · A");
    }

    [Fact]
    public async Task ASchoolSomeoneWasRemovedFrom_IsGone_TheOtherStays()
    {
        CheckIn(_dimitra, _contemporary, new DateOnly(2026, 9, 3));
        Membership patras = _db.Memberships.Single(m => m.UserId == _dimitra.Id && m.OrganizationId == _patras);
        patras.Status = MembershipStatus.Removed;
        _db.SaveChanges();

        (string text, IcalCalendar calendar) = await BuildAsync(_dimitra);

        Event(calendar, "Διδασκαλία: Acting · A");
        Assert.Single(calendar.Events);
        Assert.DoesNotContain("Patras", text);
    }

    [Fact]
    public async Task APerClassStudent_GetsTheClassesTheyCheckedInTo_NotCancelledOnes()
    {
        Booking kept = CheckIn(_dimitra, _contemporary, new DateOnly(2026, 9, 10));
        CheckIn(_dimitra, _contemporary, new DateOnly(2026, 9, 17), cancelled: true);
        // Older than four weeks: gone from the calendar, like the weekly classes' past.
        CheckIn(_dimitra, _contemporary, new DateOnly(2026, 7, 30));

        (_, IcalCalendar calendar) = await BuildAsync(_dimitra);

        CalendarEvent checkIn = Event(calendar, "Contemporary · A");
        Assert.Equal($"checkin-{kept.Id}@secretariart", checkIn.Uid);
        Assert.Equal([new DateOnly(2026, 9, 10)], Dates(checkIn));
        Assert.Equal(new TimeOnly(19, 0), TimeOnly.FromDateTime(checkIn.DtStart!.Value));
        Assert.Equal(new TimeOnly(20, 0), TimeOnly.FromDateTime(checkIn.DtEnd!.Value));
        Assert.Equal("Hall, Patras Dance Studio", checkIn.Location);
        Assert.Null(checkIn.RecurrenceRule);

        // Elena teaches it: every week, as teaching (in English, her language).
        (_, IcalCalendar elena) = await BuildAsync(_elena);
        Assert.Equal(Weekly(DayOfWeek.Thursday, Today.AddDays(-28), Today.AddDays(26 * 7), null), Dates(Event(elena, "Teaching: Contemporary · A")));
    }

    [Fact]
    public async Task AMovedClass_KeepsItsUid_WithItsNewTimes_AndAHigherSequence()
    {
        (string before, IcalCalendar first) = await BuildAsync(_giorgos);
        CalendarEvent was = Event(first, "Acting · A");

        _clock.Advance(TimeSpan.FromDays(1));
        ClassSession session = _db.ClassSessions.Single(s => s.Id == _acting.Id);
        session.Day = DayOfWeek.Wednesday;
        session.Starts = new TimeOnly(17, 0);
        session.Ends = new TimeOnly(19, 0);
        session.UpdatedAt = _clock.GetUtcNow().UtcDateTime;
        _db.SaveChanges();

        (string after, IcalCalendar second) = await BuildAsync(_giorgos);
        CalendarEvent moved = Event(second, "Acting · A");

        Assert.Equal(was.Uid, moved.Uid);
        Assert.Equal(DayOfWeek.Wednesday, moved.DtStart!.Value.DayOfWeek);
        Assert.Equal(new TimeOnly(17, 0), TimeOnly.FromDateTime(moved.DtStart.Value));
        Assert.True(moved.Sequence > was.Sequence, $"{moved.Sequence} after {was.Sequence}");
        Assert.NotEqual(before, after);
    }

    [Fact]
    public async Task Words_AreInThePersonsSavedLanguage()
    {
        // Dimitra and Giorgos read Greek, Elena English, whatever the thread's culture (en-GB in tests).
        (string greek, _) = await BuildAsync(_giorgos);
        (string english, IcalCalendar elena) = await BuildAsync(_elena);

        Assert.Contains("X-WR-CALNAME:SecretariArt: Τα μαθήματά μου", greek);
        Assert.Contains("Το πρόγραμμά σας: https://secretariart.test/schedule", greek.Replace("\r\n ", ""));
        Assert.Contains("X-WR-CALNAME:SecretariArt: My classes", english);
        Assert.Contains("NAME:SecretariArt: My classes", english);
        Assert.Contains("Your schedule: https://secretariart.test/schedule", english.Replace("\r\n ", ""));
        Event(elena, "Teaching: Ballet · A");

        // Never chose a language: English.
        _db.Users.Where(u => u.Id == _giorgos.Id).ExecuteUpdate(set => set.SetProperty(u => u.Language, (string?)null));
        Assert.Contains("X-WR-CALNAME:SecretariArt: My classes", await _calendars.BuildAsync(_giorgos.Id));
    }

    [Fact]
    public async Task TheFile_HoldsNoOnesNameOrAddress()
    {
        CheckIn(_dimitra, _contemporary, new DateOnly(2026, 9, 10));
        _db.Users.Add(new ApplicationUser { UserName = "x@test.example", Email = "x@test.example", FirstName = "Other", LastName = "Person" });
        _db.SaveChanges();

        foreach (ApplicationUser reader in new[] { _dimitra, _giorgos, _elena })
        {
            string text = (await _calendars.BuildAsync(reader.Id)).Replace("\r\n ", "");
            foreach (ApplicationUser user in _db.Users.AsNoTracking().ToList())
            {
                // Teachers' and students' names, the reader's own, and anyone's address.
                Assert.DoesNotContain(user.FirstName, text);
                Assert.DoesNotContain(user.LastName, text);
                Assert.DoesNotContain(user.Email!, text);
            }
            Assert.DoesNotContain("@test.example", text);
        }
    }

    [Fact]
    public async Task NamesASchoolTyped_AreEscaped_AndReadBackAsTyped()
    {
        Course course = _db.Courses.Single(c => c.Name == "Acting");
        course.Name = "Voice, Breath; and \\ Body";
        Classroom room = _db.Classrooms.Single(r => r.Name == "Studio 1");
        room.Name = "Studio 2\r\nBASEMENT";
        _db.SaveChanges();

        (string text, IcalCalendar calendar) = await BuildAsync(_giorgos);

        Assert.Contains(@"SUMMARY:Voice\, Breath\; and \\ Body · A", text);
        Assert.Contains(@"LOCATION:Studio 2\nBASEMENT\, Athens Drama School", text);
        // A typed new line can't start a property of its own.
        Assert.DoesNotContain("\r\nBASEMENT", text);
        CalendarEvent acting = Assert.Single(calendar.Events);
        Assert.Equal("Voice, Breath; and \\ Body · A", acting.Summary);
        Assert.Equal("Studio 2\nBASEMENT, Athens Drama School", acting.Location);
    }

    [Fact]
    public async Task SomeoneWithNoClasses_GetsAnEmptyCalendar()
    {
        (string text, IcalCalendar calendar) = await BuildAsync(_eleni);

        Assert.Empty(calendar.Events);
        Assert.StartsWith("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n", text);
        Assert.EndsWith("END:VCALENDAR\r\n", text);
    }

    // ---- Review and security fixes ----

    [Fact]
    public async Task AClassChangedToday_HidesItsPast_ButKeepsWhatsAhead()
    {
        SetDay(new DateOnly(2026, 10, 1));
        // Before any change: a past check-in on a Thursday, the class's day, and one on a Wednesday, which the class's
        // current times can't describe (it must have moved since): only the first shows.
        Booking past = CheckIn(_dimitra, _contemporary, new DateOnly(2026, 9, 24));
        CheckIn(_dimitra, _contemporary, new DateOnly(2026, 9, 23));
        Booking ahead = CheckIn(_dimitra, _contemporary, new DateOnly(2026, 10, 8));
        (_, IcalCalendar before) = await BuildAsync(_dimitra);
        Assert.Equal(new[] { $"checkin-{past.Id}@secretariart", $"checkin-{ahead.Id}@secretariart" }.Order(StringComparer.Ordinal).ToList(),
            before.Events.Where(e => e.Uid!.StartsWith("checkin-")).Select(e => e.Uid!).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(new DateOnly(2026, 9, 8), Dates(Event(before, "Ballet · A"))[0]);

        // Today Ballet moves to Wednesday, and Contemporary changes room: neither's past shows at its new time or place.
        DateTime now = _clock.GetUtcNow().UtcDateTime;
        _db.ClassSessions.Where(s => s.Id == _ballet.Id).ExecuteUpdate(set => set.SetProperty(s => s.Day, DayOfWeek.Wednesday).SetProperty(s => s.UpdatedAt, now));
        _db.ClassSessions.Where(s => s.Id == _contemporary.Id).ExecuteUpdate(set => set.SetProperty(s => s.UpdatedAt, now));

        (_, IcalCalendar after) = await BuildAsync(_dimitra);

        List<DateOnly> ballet = Dates(Event(after, "Ballet · A"));
        Assert.Equal(new DateOnly(2026, 10, 7), ballet[0]);
        Assert.All(ballet, d => Assert.Equal(DayOfWeek.Wednesday, d.DayOfWeek));
        CalendarEvent checkIn = Event(after, "Contemporary · A");
        Assert.Equal($"checkin-{ahead.Id}@secretariart", checkIn.Uid);
        Assert.Equal([new DateOnly(2026, 10, 8)], Dates(checkIn));
    }

    [Fact]
    public async Task TheSequence_RisesWhenTheWindowSlidesOn_AndStaysPutOtherwise()
    {
        // Patras has no term: Dimitra's ballet series starts four weeks back and ends 26 weeks ahead, both sliding on.
        CalendarEvent first = Event((await BuildAsync(_dimitra)).Calendar, "Ballet · A");
        _clock.Advance(TimeSpan.FromHours(2));
        CalendarEvent sameDay = Event((await BuildAsync(_dimitra)).Calendar, "Ballet · A");
        Assert.Equal(first.Sequence, sameDay.Sequence);
        Assert.Equal(first.DtStart!.Value, sameDay.DtStart!.Value);

        _clock.Advance(TimeSpan.FromDays(7));
        CalendarEvent weekLater = Event((await BuildAsync(_dimitra)).Calendar, "Ballet · A");

        Assert.Equal(first.DtStart.Value.AddDays(7), weekLater.DtStart!.Value);
        Assert.True(weekLater.Sequence > first.Sequence, $"{weekLater.Sequence} after {first.Sequence}");
        Assert.True(weekLater.LastModified!.AsUtc > first.LastModified!.AsUtc);
    }

    [Fact]
    public async Task ChangingTheTerm_RaisesTheSequence()
    {
        CalendarEvent before = Event((await BuildAsync(_giorgos)).Calendar, "Acting · A");
        _clock.Advance(TimeSpan.FromHours(1));
        _athensRules.TermEnds = new DateOnly(2026, 12, 18);
        _athensRules.UpdatedAt = _clock.GetUtcNow().UtcDateTime;
        _db.SaveChanges();

        CalendarEvent after = Event((await BuildAsync(_giorgos)).Calendar, "Acting · A");

        Assert.True(after.Sequence > before.Sequence);
    }

    [Fact]
    public async Task HasEvents_FollowsTheSameRulesAsTheFile()
    {
        // A student of a per-class course only, with no check-in yet: nothing in the file, so no download offered.
        ApplicationUser yannis = AddUser("Yannis", "Petrou", Languages.English);
        Member(yannis, _patras, MembershipRole.Student);
        Enrol(yannis, _contemporary);
        Assert.False(await _calendars.HasEventsAsync(yannis.Id));
        Assert.Empty((await BuildAsync(yannis)).Calendar.Events);
        CheckIn(yannis, _contemporary, new DateOnly(2026, 9, 10));
        Assert.True(await _calendars.HasEventsAsync(yannis.Id));

        // A school whose term is over.
        Assert.True(await _calendars.HasEventsAsync(_giorgos.Id));
        SetDay(new DateOnly(2027, 3, 1));
        Assert.False(await _calendars.HasEventsAsync(_giorgos.Id));
        Assert.False(await _calendars.HasEventsAsync(_eleni.Id));
    }

    [Fact]
    public async Task ATeacherWhoCheckedInToTheirOwnClass_HasItOnce_AsTeaching()
    {
        Member(_elena, _patras, MembershipRole.Student);
        Enrol(_elena, _contemporary);
        CheckIn(_elena, _contemporary, new DateOnly(2026, 9, 10));

        (_, IcalCalendar calendar) = await BuildAsync(_elena);

        Assert.Single(calendar.Events, e => e.Summary!.Contains("Contemporary"));
        Event(calendar, "Teaching: Contemporary · A");
        Assert.DoesNotContain(calendar.Events, e => e.Uid!.StartsWith("checkin-"));
    }

    [Fact]
    public async Task StillATeacherThere_ButNoLongerAStudent_HerCheckInsThereAreGone()
    {
        Member(_dimitra, _patras, MembershipRole.Teacher);
        CheckIn(_dimitra, _contemporary, new DateOnly(2026, 9, 10));
        Membership student = _db.Memberships.Single(m => m.UserId == _dimitra.Id && m.OrganizationId == _patras && m.Role == MembershipRole.Student);
        student.Status = MembershipStatus.Removed;
        _db.SaveChanges();

        (string text, _) = await BuildAsync(_dimitra);

        Assert.DoesNotContain("checkin-", text);
        Assert.DoesNotContain("Contemporary", text);
    }

    [Fact]
    public async Task ACheckInNamingAnotherSchoolsClass_IsLeftOut()
    {
        // A row that says Athens (where Giorgos is a student) but points at a Patras class: never shown.
        CheckIn(_giorgos, _contemporary, new DateOnly(2026, 9, 10));
        _db.Bookings.Where(b => b.StudentId == _giorgos.Id).ExecuteUpdate(set => set.SetProperty(b => b.OrganizationId, _athens));

        (string text, _) = await BuildAsync(_giorgos);

        Assert.DoesNotContain("checkin-", text);
        Assert.DoesNotContain("Patras", text);
    }

    // ---- QA fixes (22 Dec) ----

    // Sets the clock to this school wall-clock time.
    private void SetSchoolTime(DateOnly day, int hour, int minute)
    {
        DateTime utc = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, minute)), SchoolTime.Zone);
        _clock.Advance(utc - _clock.GetUtcNow().UtcDateTime);
    }

    // Moves a class to this day and start, changed now.
    private void Move(ClassSession session, DayOfWeek day, int hour)
    {
        DateTime now = _clock.GetUtcNow().UtcDateTime;
        int minutes = session.Minutes;
        _db.ClassSessions.Where(s => s.Id == session.Id).ExecuteUpdate(set => set
            .SetProperty(s => s.Day, day).SetProperty(s => s.Starts, new TimeOnly(hour, 0))
            .SetProperty(s => s.Ends, new TimeOnly(hour, 0).AddMinutes(minutes)).SetProperty(s => s.UpdatedAt, now));
    }

    // C1: "nothing before the class's last change" is the moment, not the day. Ballet (Patras, no term) moved this
    // evening to 09:00 today: this morning's 09:00 never met, so the series starts next week.
    [Fact]
    public async Task AClassMovedThisEvening_ToAnEarlierHourToday_StartsNextWeek()
    {
        DateOnly tuesday = new(2026, 10, 6);
        SetSchoolTime(tuesday, 18, 28);
        Move(_ballet, DayOfWeek.Tuesday, 9);

        List<DateOnly> dates = Dates(Event((await BuildAsync(_dimitra)).Calendar, "Ballet · A"));

        Assert.Equal(tuesday.AddDays(7), dates[0]);
    }

    // C1, the other side: moved at 08:00 to 09:00 today, today's 09:00 is still ahead, so it's there.
    [Fact]
    public async Task AClassMovedThisMorning_ToLaterToday_KeepsToday()
    {
        DateOnly tuesday = new(2026, 10, 6);
        SetSchoolTime(tuesday, 8, 0);
        Move(_ballet, DayOfWeek.Tuesday, 9);

        CalendarEvent ballet = Event((await BuildAsync(_dimitra)).Calendar, "Ballet · A");

        Assert.Equal(tuesday, Dates(ballet)[0]);
        Assert.Equal(new TimeOnly(9, 0), TimeOnly.FromDateTime(ballet.DtStart!.Value));
    }

    // C1 for check-ins: a check-in for today's class, which the change moved to a time already past, is left out; one
    // still ahead stays.
    [Fact]
    public async Task ACheckInForAClassMovedToAnHourAlreadyPast_IsLeftOut()
    {
        DateOnly thursday = new(2026, 10, 8);
        SetSchoolTime(thursday, 18, 28);
        Booking today = CheckIn(_dimitra, _contemporary, thursday);
        Booking nextWeek = CheckIn(_dimitra, _contemporary, thursday.AddDays(7));
        Move(_contemporary, DayOfWeek.Thursday, 9);

        (string text, _) = await BuildAsync(_dimitra);

        Assert.DoesNotContain($"checkin-{today.Id}@", text);
        Assert.Contains($"checkin-{nextWeek.Id}@", text);

        // A fortnight on, moved in the morning to 19:00 that day instead: still ahead, so it stays.
        SetSchoolTime(thursday.AddDays(14), 8, 0);
        Booking later = CheckIn(_dimitra, _contemporary, thursday.AddDays(14));
        Move(_contemporary, DayOfWeek.Thursday, 19);
        Assert.Contains($"checkin-{later.Id}@", (await BuildAsync(_dimitra)).Text);
    }

    // C1 boundary: a change at the very moment a meeting starts leaves that meeting out (it must start after the change).
    [Fact]
    public async Task AChangeAtTheExactStartOfAMeeting_LeavesItOut()
    {
        DateOnly tuesday = new(2026, 10, 6);
        SetSchoolTime(tuesday, 18, 0);
        Move(_ballet, DayOfWeek.Tuesday, 18);

        Assert.Equal(tuesday.AddDays(7), Dates(Event((await BuildAsync(_dimitra)).Calendar, "Ballet · A"))[0]);
    }

    // C1 boundary: a change made on the four-week window's first day, after that day's meeting, pushes the first date a
    // week on. The window's "since" doesn't describe that date, so LAST-MODIFIED never lies ahead of now.
    [Fact]
    public async Task AChangeOnTheWindowsFirstDay_PushingAWeek_DatesFromTheChange_NotTheFuture()
    {
        DateOnly windowDay = new(2026, 10, 6);
        SetSchoolTime(windowDay, 18, 28);
        Move(_ballet, DayOfWeek.Tuesday, 9);
        DateTime changed = _clock.GetUtcNow().UtcDateTime;
        SetSchoolTime(windowDay.AddDays(7 * CalendarService.WeeksBack), 12, 0);

        CalendarEvent ballet = Event((await BuildAsync(_dimitra)).Calendar, "Ballet · A");

        Assert.Equal(windowDay.AddDays(7), Dates(ballet)[0]);
        // Patras has no term end, so the 26-week end may have moved since (today, here): never later than now.
        Assert.InRange(ballet.LastModified!.AsUtc, changed, _clock.GetUtcNow().UtcDateTime);
    }

    // C2: two changes of dates seconds apart, in the same minute, each raise SEQUENCE.
    [Fact]
    public async Task TwoMovesSecondsApart_EachRaiseTheSequence()
    {
        SetSchoolTime(new DateOnly(2026, 10, 6), 18, 29);
        int before = Event((await BuildAsync(_giorgos)).Calendar, "Acting · A").Sequence;

        _clock.Advance(TimeSpan.FromSeconds(13));
        Move(_acting, DayOfWeek.Wednesday, 11);
        CalendarEvent first = Event((await BuildAsync(_giorgos)).Calendar, "Acting · A");
        _clock.Advance(TimeSpan.FromSeconds(6));
        Move(_acting, DayOfWeek.Tuesday, 10);
        CalendarEvent second = Event((await BuildAsync(_giorgos)).Calendar, "Acting · A");

        Assert.True(first.Sequence > before, $"{first.Sequence} after {before}");
        Assert.True(second.Sequence > first.Sequence, $"{second.Sequence} after {first.Sequence}");
        Assert.NotEqual(first.DtStart!.Value, second.DtStart!.Value);
    }
}
