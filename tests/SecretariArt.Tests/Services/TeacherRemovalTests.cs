using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.Tests.Integration;

namespace SecretariArt.Tests.Services;

// B6 step 2: removing a teacher (MembershipService.RemoveAsync and PreviewRemovalAsync), modelled on Dimitra. At
// Athens she teaches Acting groups A (Tuesdays 18:00, per class, Giorgos checked in to next week's) and B (no classes
// yet), with Petros also on Acting's teacher list, and has posted two periods of availability. At Patras she studies
// Ballet, Tuesdays 18:00: the clash with her Athens class. At the Lyceum she teaches Mime and has posted availability.
// The clock starts on Tuesday 1 September 2026, 12:00 in Athens.
public sealed class TeacherRemovalTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly MembershipService _memberships;
    private readonly ScheduleService _schedule;
    private readonly BookingService _bookings;
    private readonly AvailabilityService _availability;
    private readonly TimetableDraftService _drafts;
    private readonly GenerationSlots _slots;

    private readonly ApplicationUser _admin;
    private readonly ApplicationUser _dimitra;
    private readonly ApplicationUser _petros;
    private readonly ApplicationUser _giorgos;
    private readonly int _athens;
    private readonly int _patras;
    private readonly int _lyceum;
    private readonly CourseGroup _actingA;
    private readonly CourseGroup _actingB;
    private readonly CourseGroup _ballet;
    private readonly CourseGroup _mime;
    private readonly ClassSession _actingClass;
    private readonly ClassSession _balletClass;
    private readonly Classroom _athensRoom;
    private static readonly DateOnly NextTuesday = new(2026, 9, 8);

    public TeacherRemovalTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();

        var notifications = TestEmail.Notifications(_db, _clock);
        var billing = new BillingService(_db, notifications, _clock, TestText.Payments);
        var rules = new RulesService(_db, _clock, TestText.Admin);
        _memberships = new MembershipService(_db, _clock, notifications, billing, TestEmail.Settings(), TestText.Account, TestText.Admin);
        _schedule = new ScheduleService(_db, rules, notifications, _clock, TestText.Schedule);
        _bookings = new BookingService(_db, _clock, TestText.Schedule);
        _availability = new AvailabilityService(_db, _memberships, rules, TestText.Schedule);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Generation:TimeLimitSeconds"] = "5" }).Build();
        _slots = new GenerationSlots(configuration);
        _drafts = new TimetableDraftService(_db, _schedule, notifications, _clock, configuration, _slots, TestText.Schedule);

        _admin = AddUser("Eleni");
        _dimitra = AddUser("Dimitra");
        _petros = AddUser("Petros");
        _giorgos = AddUser("Giorgos");
        _athens = AddOrganization("Athens");
        _patras = AddOrganization("Patras");
        _lyceum = AddOrganization("Lyceum");
        Member(_admin, _athens, MembershipRole.Admin);
        Member(_dimitra, _athens, MembershipRole.Teacher);
        Member(_petros, _athens, MembershipRole.Teacher);
        Member(_giorgos, _athens, MembershipRole.Student);
        Member(_dimitra, _patras, MembershipRole.Student);
        Member(_dimitra, _lyceum, MembershipRole.Teacher);

        var acting = new Course
        {
            OrganizationId = _athens, Name = "Acting", SessionMinutes = 120, SessionsPerWeek = 1, Pricing = CoursePricing.PerClass, Price = 15,
            Teachers = [new CourseTeacher { TeacherId = _dimitra.Id }, new CourseTeacher { TeacherId = _petros.Id }],
        };
        _actingA = new CourseGroup { OrganizationId = _athens, Course = acting, Name = "A", Capacity = 10, TeacherId = _dimitra.Id };
        _actingB = new CourseGroup { OrganizationId = _athens, Course = acting, Name = "B", Capacity = 10, TeacherId = _dimitra.Id };
        _ballet = Group(_patras, "Ballet", null);
        _mime = Group(_lyceum, "Mime", _dimitra.Id);
        _db.CourseGroups.AddRange(_actingA, _actingB);
        _db.SaveChanges();

        _athensRoom = new Classroom { OrganizationId = _athens, Name = "Studio 1", Capacity = 20 };
        _db.Classrooms.Add(_athensRoom);
        _db.SaveChanges();
        _actingClass = Class(_actingA, _athensRoom, DayOfWeek.Tuesday);
        _balletClass = Class(_ballet, new Classroom { OrganizationId = _patras, Name = "Barre", Capacity = 20 }, DayOfWeek.Tuesday);
        Class(_mime, new Classroom { OrganizationId = _lyceum, Name = "Hall", Capacity = 20 }, DayOfWeek.Thursday);

        _db.Enrolments.AddRange(
            new Enrolment { OrganizationId = _athens, StudentId = _giorgos.Id, CourseId = _actingA.CourseId, GroupId = _actingA.Id },
            new Enrolment { OrganizationId = _patras, StudentId = _dimitra.Id, CourseId = _ballet.CourseId, GroupId = _ballet.Id });
        _db.TeacherAvailability.AddRange(
            Slot(_athens, DayOfWeek.Tuesday, 17, 21), Slot(_athens, DayOfWeek.Thursday, 9, 13), Slot(_lyceum, DayOfWeek.Thursday, 17, 21));
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _slots.Dispose();
        _db.Dispose();
        _connection.Dispose();
    }

    // ---- Setup helpers ----

    private ApplicationUser AddUser(string name)
    {
        var user = new ApplicationUser { EmailConfirmed = true, UserName = $"{name}@test.example", Email = $"{name}@test.example", FirstName = name, LastName = "Test" };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private int AddOrganization(string name)
    {
        var organization = new Organization
        {
            Name = name, City = name, ContactEmail = "x@test.example", Status = OrganizationStatus.Active,
            InviteCode = name.ToUpperInvariant() + "1", RequestedById = _admin.Id,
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

    private CourseGroup Group(int organizationId, string course, string? teacherId)
    {
        var group = new CourseGroup
        {
            OrganizationId = organizationId, Name = "A", Capacity = 10, TeacherId = teacherId,
            Course = new Course
            {
                OrganizationId = organizationId, Name = course, SessionMinutes = 120, SessionsPerWeek = 1, Pricing = CoursePricing.Monthly, Price = 80,
                Teachers = teacherId == null ? [] : [new CourseTeacher { TeacherId = teacherId }],
            },
        };
        _db.CourseGroups.Add(group);
        _db.SaveChanges();
        return group;
    }

    private ClassSession Class(CourseGroup group, Classroom room, DayOfWeek day)
    {
        var session = new ClassSession
        {
            OrganizationId = group.OrganizationId, Group = group, Classroom = room, Day = day, Starts = new TimeOnly(18, 0), Ends = new TimeOnly(20, 0),
        };
        _db.ClassSessions.Add(session);
        _db.SaveChanges();
        return session;
    }

    private TeacherAvailability Slot(int organizationId, DayOfWeek day, int from, int to) => new()
    {
        OrganizationId = organizationId, TeacherId = _dimitra.Id, Day = day, From = new TimeOnly(from, 0), To = new TimeOnly(to, 0),
    };

    private Task<ServiceResult> RemoveTeacher(ApplicationUser person) =>
        _memberships.RemoveAsync(_athens, person.Id, [MembershipRole.Teacher], _admin.Id);

    private Membership MembershipOf(ApplicationUser user, int organizationId, MembershipRole role) =>
        _db.Memberships.AsNoTracking().Single(m => m.UserId == user.Id && m.OrganizationId == organizationId && m.Role == role);

    private string? TeacherOf(CourseGroup group) => _db.CourseGroups.AsNoTracking().Single(g => g.Id == group.Id).TeacherId;

    private List<string> CourseTeachers(int courseId) =>
        _db.CourseTeachers.AsNoTracking().Where(t => t.CourseId == courseId).Select(t => t.TeacherId).OrderBy(id => id).ToList();

    // ---- The teacher's side ----

    [Fact]
    public async Task RemovingATeacher_TakesThemOffTheirGroups_TheCourseList_AndTheirAvailabilityHere()
    {
        ServiceResult result = await RemoveTeacher(_dimitra);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("Dimitra Test is no longer a teacher here. 2 groups have no teacher now: choose one on the course page.", result.Message);
        Membership removed = MembershipOf(_dimitra, _athens, MembershipRole.Teacher);
        Assert.Equal(MembershipStatus.Removed, removed.Status);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, removed.RemovedAt);
        Assert.Equal(_admin.Id, removed.RemovedById);
        Assert.Null(TeacherOf(_actingA));
        Assert.Null(TeacherOf(_actingB));
        // Petros stays on Acting's list; only Dimitra comes off it.
        Assert.Equal([_petros.Id], CourseTeachers(_actingA.CourseId));
        Assert.False(await _db.TeacherAvailability.AnyAsync(a => a.OrganizationId == _athens));
    }

    [Fact]
    public async Task RemovingATeacher_KeepsTheClasses_WithNoTeacherYet_AndTheirStudentsCheckIns()
    {
        Assert.True((await _bookings.BookAsync(_giorgos.Id, _actingClass.Id, NextTuesday)).Succeeded);

        Assert.True((await RemoveTeacher(_dimitra)).Succeeded);

        SessionView? view = await _schedule.FindAsync(_athens, _actingClass.Id);
        Assert.NotNull(view);
        Assert.Empty(view.Problems);
        Assert.Contains("Group A has no teacher yet.", view.Warnings.Words());
        Booking booking = await _db.Bookings.AsNoTracking().SingleAsync(b => b.StudentId == _giorgos.Id);
        Assert.Null(booking.CancelledAt);
        Assert.True(await _db.Enrolments.AnyAsync(e => e.GroupId == _actingA.Id && e.StudentId == _giorgos.Id));
    }

    [Fact]
    public async Task RemovingATeacher_TellsOnlyThem_NotTheGroupsStudents()
    {
        // As when a course's teacher list changes, the group's students aren't told; the person removed hears about
        // it all at once (step 4), naming only Athens though she also studies at Patras and teaches at the Lyceum.
        Assert.True((await RemoveTeacher(_dimitra)).Succeeded);

        Notification notice = Assert.Single(await _db.Notifications.AsNoTracking().ToListAsync());
        Assert.Equal(_dimitra.Id, notice.UserId);
        Assert.Equal(_athens, notice.OrganizationId);
        Assert.Equal("Athens: you're no longer a teacher there. You no longer teach Acting (group A) and Acting (group B).", notice.Text);
        Assert.Null(notice.Url);

        EmailMessage email = Assert.Single(TestEmail.Queued(_db));
        Assert.Equal(_dimitra.Email, email.To);
        Assert.Equal("You're no longer a teacher at Athens", email.Subject);
        Assert.Equal("Hello Dimitra,\n\nYou're no longer a teacher at Athens. You no longer teach Acting (group A) and Acting (group B).\n" +
                     "\n-- \nYou get this email because you were a teacher at Athens.\nSent by SecretariArt for Athens.\n" +
                     // Step 8: the school has no office email.
                     "Replies to this email aren't read: please contact Athens directly.\n" +
                     // Step 5: an email that can't be turned off links only to the email settings.
                     $"Manage your email settings: {TestEmail.PublicUrl}/account/emails\n", email.Body);
        Assert.DoesNotContain("Patras", email.Subject + email.Body + email.HtmlBody);
        Assert.DoesNotContain("Lyceum", email.Subject + email.Body + email.HtmlBody);
        Assert.DoesNotContain("My payments", email.Body);
    }

    [Fact]
    public async Task RemovingATeacherAndStudent_TellsThemOnce_AboutBoth()
    {
        Member(_petros, _athens, MembershipRole.Student);
        _db.Enrolments.Add(new Enrolment { OrganizationId = _athens, StudentId = _petros.Id, CourseId = _actingB.CourseId, GroupId = _actingB.Id });
        _db.CourseGroups.Single(g => g.Id == _actingA.Id).TeacherId = _petros.Id;
        _db.Charges.Add(new Charge
        {
            OrganizationId = _athens, StudentId = _petros.Id, Description = "Costume hire", Amount = 35, DueOn = new DateOnly(2026, 9, 20),
            CreatedAt = _clock.GetUtcNow().UtcDateTime,
        });
        _db.SaveChanges();

        Assert.True((await _memberships.RemoveAsync(_athens, _petros.Id, [MembershipRole.Student, MembershipRole.Teacher], _admin.Id)).Succeeded);

        Notification notice = Assert.Single(await _db.Notifications.AsNoTracking().Where(n => n.UserId == _petros.Id).ToListAsync());
        Assert.Equal("Athens: you're no longer a teacher and student there. You no longer teach Acting (group A). " +
                     "What you still owe there is on My payments.", notice.Text);
        Assert.Equal("/payments", notice.Url);
        EmailMessage email = Assert.Single(TestEmail.Queued(_db));
        Assert.Equal(_petros.Email, email.To);
        Assert.Equal("You're no longer a teacher and student at Athens", email.Subject);
        Assert.Contains($"What you still owe there is on My payments:\n{TestEmail.PublicUrl}/payments\n", email.Body);
    }

    [Fact]
    public async Task RemovingATeacher_TheirScheduleDropsThoseClasses_AndTheTuesdayClashGoes()
    {
        var before = await _schedule.GetPersonalAsync(_dimitra.Id);
        Assert.Contains(before, s => s.Session.Id == _actingClass.Id && s.Clash != null);
        Assert.Contains(before, s => s.Session.Id == _balletClass.Id && s.Clash != null);
        Assert.Contains((await _schedule.LoadContextAsync(_patras)).TaughtElsewhere, s => s.Id == _actingClass.Id);

        Assert.True((await RemoveTeacher(_dimitra)).Succeeded);

        // Her own schedule only counts classes where she's an approved teacher, so it would drop the Athens class on
        // the removed membership alone.
        var after = await _schedule.GetPersonalAsync(_dimitra.Id);
        Assert.DoesNotContain(after, s => s.Organization.Id == _athens);
        PersonalSession ballet = Assert.Single(after, s => s.Session.Id == _balletClass.Id);
        Assert.Null(ballet.Clash);
        Assert.Single(after, s => s.Organization.Id == _lyceum && s.Teaching);
        // What proves she's off the group: Patras's checks read who teaches a class from the group, whatever the
        // membership, and no longer see her teaching the Athens class (nor Athens's own checks a teacher on it).
        Assert.DoesNotContain((await _schedule.LoadContextAsync(_patras)).TaughtElsewhere, s => s.Id == _actingClass.Id);
        Assert.DoesNotContain((await _schedule.LoadContextAsync(_athens)).Groups, g => g.TeacherId == _dimitra.Id);
    }

    [Fact]
    public async Task RemovingATeacherAtAthens_ChangesNothingAtTheirOtherSchools_OnlyPatrassWarningGoes()
    {
        SessionView balletBefore = (await _schedule.FindAsync(_patras, _balletClass.Id))!;
        Assert.Contains("1 student has a class at another organisation then.", balletBefore.Warnings.Words());

        Assert.True((await RemoveTeacher(_dimitra)).Succeeded);

        // Patras: her studies untouched, and the clash warning on the Ballet class is gone (its own data unchanged).
        Assert.Equal(MembershipStatus.Active, MembershipOf(_dimitra, _patras, MembershipRole.Student).Status);
        Assert.True(await _db.Enrolments.AnyAsync(e => e.OrganizationId == _patras && e.StudentId == _dimitra.Id));
        SessionView balletAfter = (await _schedule.FindAsync(_patras, _balletClass.Id))!;
        Assert.DoesNotContain("1 student has a class at another organisation then.", balletAfter.Warnings.Words());
        // The Lyceum: still her group, her course, her availability.
        Assert.Equal(MembershipStatus.Active, MembershipOf(_dimitra, _lyceum, MembershipRole.Teacher).Status);
        Assert.Equal(_dimitra.Id, TeacherOf(_mime));
        Assert.Equal([_dimitra.Id], CourseTeachers(_mime.CourseId));
        Assert.True(await _db.TeacherAvailability.AnyAsync(a => a.OrganizationId == _lyceum && a.TeacherId == _dimitra.Id));
        Assert.False(await _db.Notifications.AnyAsync(n => n.OrganizationId != _athens));
        // And her availability page offers the Lyceum only; a crafted post for Athens is refused.
        Assert.Equal([_lyceum], (await _availability.GetForTeacherAsync(_dimitra.Id)).Select(p => p.Organization.Id));
        ServiceResult crafted = await _availability.AddAsync(_dimitra.Id,
            new AvailabilityInput(_athens, DayOfWeek.Monday, new TimeOnly(10, 0), new TimeOnly(12, 0)));
        Assert.Equal(TestText.Schedule[AvailabilityService.NotATeacher], crafted.Error);
    }

    [Fact]
    public async Task RemovingAStudentAndATeacherAtOnce_TakesBothSides_InOneCall()
    {
        // Petros also studies Acting at Athens, in group B (which Dimitra teaches); he teaches group A from now on.
        Member(_petros, _athens, MembershipRole.Student);
        _db.Enrolments.Add(new Enrolment { OrganizationId = _athens, StudentId = _petros.Id, CourseId = _actingB.CourseId, GroupId = _actingB.Id });
        _db.CourseGroups.Single(g => g.Id == _actingA.Id).TeacherId = _petros.Id;
        _db.SaveChanges();

        ServiceResult result = await _memberships.RemoveAsync(_athens, _petros.Id, [MembershipRole.Student, MembershipRole.Teacher], _admin.Id);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("Petros Test is no longer a teacher and student here. 1 group has no teacher now: choose one on the course page.", result.Message);
        Assert.Equal(MembershipStatus.Removed, MembershipOf(_petros, _athens, MembershipRole.Teacher).Status);
        Assert.Equal(MembershipStatus.Removed, MembershipOf(_petros, _athens, MembershipRole.Student).Status);
        Assert.False(await _db.Enrolments.AnyAsync(e => e.StudentId == _petros.Id));
        Assert.Null(TeacherOf(_actingA));
        Assert.Equal(_dimitra.Id, TeacherOf(_actingB));
        Assert.Equal([_dimitra.Id], CourseTeachers(_actingA.CourseId));
    }

    [Fact]
    public async Task RemovingATeacherWhoTeachesNothing_SaysNothingAboutGroups()
    {
        ServiceResult result = await RemoveTeacher(_petros);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("Petros Test is no longer a teacher here.", result.Message);
        Assert.Equal([_dimitra.Id], CourseTeachers(_actingA.CourseId));
    }

    [Fact]
    public async Task RemovingATeacher_Twice_SaysAlreadyRemoved()
    {
        Assert.True((await RemoveTeacher(_dimitra)).Succeeded);

        ServiceResult again = await RemoveTeacher(_dimitra);

        Assert.False(again.Succeeded);
        Assert.Equal("Dimitra Test was already removed as a teacher.", again.Error);
    }

    // A context on the same database, for a removal that something else happens during.
    private (MembershipService Service, SecretariArtDbContext Db) RemovalWith(Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor interceptor)
    {
        var db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection)
            .AddInterceptors(interceptor).Options);
        var notifications = TestEmail.Notifications(db, _clock);
        return (new MembershipService(db, _clock, notifications, new BillingService(db, notifications, _clock, TestText.Payments), TestEmail.Settings(), TestText.Account, TestText.Admin), db);
    }

    [Fact]
    public async Task TwoAdminsRemovingATeacherWithNothingToDelete_OnlyTheFirstSucceeds()
    {
        // Petros teaches no group and has no availability: nothing but the claim tells the two removals apart.
        var (slower, slowerDb) = RemovalWith(new RaceBeforeTransaction(async () =>
            Assert.True((await RemoveTeacher(_petros)).Succeeded)));
        await using (slowerDb)
        {
            ServiceResult result = await slower.RemoveAsync(_athens, _petros.Id, [MembershipRole.Teacher], "second-admin");

            Assert.False(result.Succeeded);
            Assert.Equal("Petros Test was already removed as a teacher.", result.Error);
            Assert.Equal(_admin.Id, MembershipOf(_petros, _athens, MembershipRole.Teacher).RemovedById);
        }
    }

    [Fact]
    public async Task TheTeacherChangingTheirAvailabilityDuringTheRemoval_UndoesIt_AndAsksToTryAgain()
    {
        // Dimitra deletes her Thursday availability a moment before the removal saves.
        var (memberships, raceDb) = RemovalWith(new RaceBeforeSave(async context =>
        {
            await context.Set<TeacherAvailability>().Where(a => a.OrganizationId == _athens && a.Day == DayOfWeek.Thursday).ExecuteDeleteAsync();
            return true;
        }));
        await using (raceDb)
        {
            ServiceResult result = await memberships.RemoveAsync(_athens, _dimitra.Id, [MembershipRole.Teacher], _admin.Id);

            Assert.False(result.Succeeded);
            Assert.Equal("Something changed at the same moment; try again.", result.Error);
        }
        Assert.Equal(MembershipStatus.Active, MembershipOf(_dimitra, _athens, MembershipRole.Teacher).Status);
        Assert.Equal(_dimitra.Id, TeacherOf(_actingA));
        Assert.Equal(new[] { _dimitra.Id, _petros.Id }.Order().ToList(), CourseTeachers(_actingA.CourseId));
        Assert.Equal(2, await _db.TeacherAvailability.CountAsync(a => a.OrganizationId == _athens));
        Assert.True((await RemoveTeacher(_dimitra)).Succeeded);
    }

    // ---- Drafts ----

    [Fact]
    public async Task ADraftNamingTheirGroup_StillWorks_WithNoTeacherYet()
    {
        // A Fill the gaps draft made while Dimitra taught group B: Thursday 10:00, inside her availability then.
        _db.ScheduleDrafts.Add(new ScheduleDraft
        {
            OrganizationId = _athens, Mode = GenerationMode.FillGaps, CreatedById = _admin.Id, CreatedAt = _clock.GetUtcNow().UtcDateTime,
            Sessions = [new DraftSession
            {
                GroupId = _actingB.Id, ClassroomId = _athensRoom.Id, Day = DayOfWeek.Thursday, Starts = new TimeOnly(10, 0), Ends = new TimeOnly(12, 0),
                GroupLabel = "Acting (group B)",
            }],
        });
        _db.SaveChanges();

        Assert.True((await RemoveTeacher(_dimitra)).Succeeded);

        DraftView? view = await _drafts.GetAsync(_athens);
        Assert.NotNull(view);
        Assert.Empty(view.OutOfDate);
        Assert.True(view.CanUse);
        DraftClass added = Assert.Single(view.Classes, c => c.IsNew);
        Assert.Contains("Group B has no teacher yet.", added.Warnings.Words());
        Assert.True((await _drafts.UseAsync(_athens)).Succeeded);
        Assert.True(await _db.ClassSessions.AnyAsync(s => s.GroupId == _actingB.Id && s.Day == DayOfWeek.Thursday));
    }

    // ---- The preview ----

    [Fact]
    public async Task Preview_ListsTheGroupsTheyTeach_TheCourses_AndTheirAvailabilityHere()
    {
        RemovalPreview? preview = await _memberships.PreviewRemovalAsync(_athens, _dimitra.Id);

        Assert.NotNull(preview);
        Assert.Equal([MembershipRole.Teacher], preview.Roles);
        Assert.Null(preview.Student);
        Assert.NotNull(preview.Teacher);
        Assert.Equal(
            [new TaughtGroup(_actingA.Id, _actingA.CourseId, "Acting", "Acting (group A)", 1), new TaughtGroup(_actingB.Id, _actingB.CourseId, "Acting", "Acting (group B)", 0)],
            preview.Teacher.Groups);
        // Not the Lyceum's Mime course or availability.
        Assert.Equal(1, preview.Teacher.Courses);
        Assert.Equal(2, preview.Teacher.AvailabilitySlots);
        Assert.Equal(_dimitra.Id, TeacherOf(_actingA));
    }

    [Fact]
    public async Task Preview_ForATeacherAndStudent_HasBothSides()
    {
        Member(_petros, _athens, MembershipRole.Student);

        RemovalPreview preview = (await _memberships.PreviewRemovalAsync(_athens, _petros.Id))!;

        Assert.Equal([MembershipRole.Teacher, MembershipRole.Student], preview.Roles);
        Assert.Equal(new StudentRemoval(0, 0, 0, 0m), preview.Student);
        Assert.Empty(preview.Teacher!.Groups);
        Assert.Equal(1, preview.Teacher.Courses);
        Assert.Equal(0, preview.Teacher.AvailabilitySlots);
    }

    // ---- Coming back (step 5, Q5) ----

    [Fact]
    public async Task ATeacherBack_TeachesNothingYet_AndCanPostAvailabilityAgain()
    {
        Assert.True((await RemoveTeacher(_dimitra)).Succeeded);
        _clock.Advance(TimeSpan.FromDays(2));

        Assert.True((await _memberships.JoinAsync(_dimitra.Id, "ATHENS1", MembershipRole.Teacher)).Succeeded);
        // Asking again is not being back: a pending teacher can't post availability yet.
        var slot = new AvailabilityInput(_athens, DayOfWeek.Wednesday, new TimeOnly(10, 0), new TimeOnly(14, 0));
        Assert.False((await _availability.AddAsync(_dimitra.Id, slot)).Succeeded);
        Assert.True((await _memberships.ApproveAsync(_athens, MembershipOf(_dimitra, _athens, MembershipRole.Teacher).Id, _admin.Id)).Succeeded);

        // Nothing comes back with the role: no groups, not on Acting's list, no availability here.
        Assert.Null(TeacherOf(_actingA));
        Assert.Null(TeacherOf(_actingB));
        Assert.Equal([_petros.Id], CourseTeachers(_actingA.CourseId));
        Assert.False(await _db.TeacherAvailability.AnyAsync(a => a.OrganizationId == _athens));
        // The Lyceum's are untouched throughout.
        Assert.Equal(_dimitra.Id, TeacherOf(_mime));
        Assert.Single(await _db.TeacherAvailability.Where(a => a.OrganizationId == _lyceum).ToListAsync());

        // But she can post her availability here again, and the admin can choose her for a group.
        ServiceResult posted = await _availability.AddAsync(_dimitra.Id, slot);
        Assert.True(posted.Succeeded, posted.Error);
        Assert.Contains(_dimitra.Id, (await _memberships.GetActivePeopleAsync(_athens, MembershipRole.Teacher)).Select(u => u.Id));
    }
}
