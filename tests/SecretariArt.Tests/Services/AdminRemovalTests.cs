using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.Tests.Integration;

namespace SecretariArt.Tests.Services;

// B6 step 7: removing an admin (MembershipService.RemoveAsync with the Admin role; Q1: several admins per school, never
// none). The Atelier has three admins: Eleni (who acts in most tests), Anna, and Kostas, who also teaches its Acting
// group. The Studio has one: Nikos, who also teaches there. The Duo has exactly two, Alpha and Beta, for the races.
public sealed class AdminRemovalTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly CapturedEmails _emails = TestEmail.Sender();
    private readonly MembershipService _memberships;

    private readonly ApplicationUser _eleni, _anna, _kostas, _nikos, _alpha, _beta;
    private readonly int _atelier, _studio, _duo, _actingGroup;

    public AdminRemovalTests()
    {
        _connection.Open();
        _db = NewContext();
        _db.Database.EnsureCreated();
        _memberships = Service(_db, _emails);

        _eleni = AddUser("eleni");
        _anna = AddUser("anna");
        _kostas = AddUser("kostas");
        _nikos = AddUser("nikos");
        _alpha = AddUser("alpha");
        _beta = AddUser("beta");
        _atelier = AddOrganization("Atelier");
        _studio = AddOrganization("Studio");
        _duo = AddOrganization("Duo");
        Member(_eleni, _atelier, MembershipRole.Admin);
        Member(_anna, _atelier, MembershipRole.Admin);
        Member(_kostas, _atelier, MembershipRole.Admin);
        Member(_kostas, _atelier, MembershipRole.Teacher);
        Member(_nikos, _studio, MembershipRole.Admin);
        Member(_nikos, _studio, MembershipRole.Teacher);
        Member(_alpha, _duo, MembershipRole.Admin);
        Member(_beta, _duo, MembershipRole.Admin);

        var group = new CourseGroup
        {
            OrganizationId = _atelier, Name = "A", Capacity = 10, TeacherId = _kostas.Id,
            Course = new Course { OrganizationId = _atelier, Name = "Acting", SessionMinutes = 120, SessionsPerWeek = 1 },
        };
        _db.CourseGroups.Add(group);
        _db.SaveChanges();
        _actingGroup = group.Id;
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private SecretariArtDbContext NewContext(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).AddInterceptors(interceptors).Options);

    private MembershipService Service(SecretariArtDbContext db, CapturedEmails emails)
    {
        var notifications = new NotificationService(db, _clock);
        return new MembershipService(db, _clock, notifications, new BillingService(db, notifications, _clock),
            emails, TestEmail.Settings(), TestEmail.Log);
    }

    private ApplicationUser AddUser(string name)
    {
        var user = new ApplicationUser { UserName = $"{name}@test.example", Email = $"{name}@test.example", FirstName = name, LastName = "Test" };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private int AddOrganization(string name)
    {
        var organization = new Organization
        {
            Name = name, City = "Athens", ContactEmail = "x@test.example", Status = OrganizationStatus.Active,
            InviteCode = name.ToUpperInvariant() + "1", RequestedById = _db.Users.First().Id,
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

    private MembershipStatus StatusOf(ApplicationUser user, int organizationId, MembershipRole role) =>
        _db.Memberships.AsNoTracking().Single(m => m.UserId == user.Id && m.OrganizationId == organizationId && m.Role == role).Status;

    private List<Notification> NotificationsOf(ApplicationUser user) =>
        _db.Notifications.AsNoTracking().Where(n => n.UserId == user.Id).ToList();

    private int ActiveAdmins(int organizationId) =>
        _db.Memberships.AsNoTracking().Count(m => m.OrganizationId == organizationId && m.Role == MembershipRole.Admin && m.Status == MembershipStatus.Active);

    private static string OnlyAdmin(string who) =>
        $"{who} the only admin here, and the school needs at least one: make someone else an admin first.";

    [Fact]
    public async Task AnAdmin_RemovesAnotherAdmin_WhoLosesTheAdminPagesAtOnce()
    {
        ServiceResult result = await _memberships.RemoveAsync(_atelier, _anna.Id, [MembershipRole.Admin], _eleni.Id);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("anna Test is no longer an admin here.", result.Message);
        Membership row = _db.Memberships.AsNoTracking().Single(m => m.UserId == _anna.Id && m.OrganizationId == _atelier);
        Assert.Equal((MembershipStatus.Removed, _clock.GetUtcNow().UtcDateTime, _eleni.Id), (row.Status, row.RemovedAt, row.RemovedById));
        Assert.False(await _memberships.IsActiveAdminAsync(_anna.Id, _atelier));
        Assert.Equal(2, ActiveAdmins(_atelier));
    }

    [Fact]
    public async Task TheRemovedAdmin_GetsTheBellAndEmail_TheOtherAdminsABell_NotTheOneWhoDidIt_NorAnotherSchool()
    {
        Assert.True((await _memberships.RemoveAsync(_atelier, _anna.Id, [MembershipRole.Admin], _eleni.Id, "https://x.test/")).Succeeded);

        Notification bell = Assert.Single(NotificationsOf(_anna));
        Assert.Equal("Atelier: you're no longer an admin there.", bell.Text);
        Assert.Null(bell.Url);
        EmailMessage email = Assert.Single(_emails.All);
        Assert.Equal((_anna.Email, "You're no longer an admin at Atelier"), (email.To, email.Subject));
        Assert.Contains("You're no longer an admin at Atelier.", email.Body);

        Notification told = Assert.Single(NotificationsOf(_kostas));
        Assert.Equal("Atelier: eleni Test removed anna Test as an admin.", told.Text);
        Assert.Equal(($"/admin/{_atelier}/members", _atelier), (told.Url, told.OrganizationId));
        Assert.Empty(NotificationsOf(_eleni));
        Assert.Empty(NotificationsOf(_nikos));
        Assert.Empty(NotificationsOf(_alpha));
    }

    [Fact]
    public async Task RemovingTheTeacherSide_TellsNoOtherAdmin()
    {
        Assert.True((await _memberships.RemoveAsync(_atelier, _kostas.Id, [MembershipRole.Teacher], _eleni.Id)).Succeeded);

        Assert.Empty(NotificationsOf(_anna));
        Assert.Equal(MembershipStatus.Active, StatusOf(_kostas, _atelier, MembershipRole.Admin));
    }

    [Fact]
    public async Task AnAdminWhoTeaches_BothTicked_LosesBoth_AndTheirGroupNeedsATeacher()
    {
        ServiceResult result = await _memberships.RemoveAsync(_atelier, _kostas.Id, [MembershipRole.Admin, MembershipRole.Teacher], _eleni.Id);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("kostas Test is no longer an admin and teacher here. 1 group has no teacher now: choose one on the course page.", result.Message);
        Assert.Equal(MembershipStatus.Removed, StatusOf(_kostas, _atelier, MembershipRole.Admin));
        Assert.Equal(MembershipStatus.Removed, StatusOf(_kostas, _atelier, MembershipRole.Teacher));
        Assert.Null(_db.CourseGroups.AsNoTracking().Single(g => g.Id == _actingGroup).TeacherId);
        Assert.StartsWith("Atelier: you're no longer an admin and teacher there. You no longer teach Acting", Assert.Single(NotificationsOf(_kostas)).Text);
        Assert.Equal("Atelier: eleni Test removed kostas Test as an admin and teacher. 1 group has no teacher now.", Assert.Single(NotificationsOf(_anna)).Text);
    }

    [Fact]
    public async Task RemovingYourself_IsAllowedWhileAnotherAdminRemains()
    {
        ServiceResult result = await _memberships.RemoveAsync(_atelier, _eleni.Id, [MembershipRole.Admin], _eleni.Id);

        Assert.True(result.Succeeded, result.Error);
        // They land on Home, so the message names the school.
        Assert.Equal("You're no longer an admin at Atelier.", result.Message);
        Assert.False(await _memberships.IsActiveAdminAsync(_eleni.Id, _atelier));
        Assert.Equal("Atelier: eleni Test removed themselves as an admin.", Assert.Single(NotificationsOf(_anna)).Text);
        Assert.Equal("Atelier: eleni Test removed themselves as an admin.", Assert.Single(NotificationsOf(_kostas)).Text);
        Assert.Equal("Atelier: you're no longer an admin there.", Assert.Single(NotificationsOf(_eleni)).Text);
    }

    [Theory]
    [InlineData("themselves")]
    [InlineData("a crafted post from an admin of another school")]
    public async Task TheLastAdmin_IsRefused_ForTheWholeForm_AndNothingChanges(string by)
    {
        bool self = by == "themselves";
        ServiceResult result = await _memberships.RemoveAsync(_studio, _nikos.Id, [MembershipRole.Admin], self ? _nikos.Id : _eleni.Id);

        Assert.False(result.Succeeded);
        Assert.Null(result.Field);
        // Someone else can only be an admin elsewhere (here they would be a second admin): stopped before the rule.
        Assert.Equal(self ? OnlyAdmin("You're") : "You're no longer an admin here.", result.Error);
        Assert.Equal(MembershipStatus.Active, StatusOf(_nikos, _studio, MembershipRole.Admin));
        Assert.Empty(_db.Notifications.AsNoTracking());
        Assert.Empty(_emails.All);
    }

    [Fact]
    public async Task TheLastAdminWhoTeaches_CanLoseTheTeacherRole_ButAskingForBothChangesNothing()
    {
        ServiceResult both = await _memberships.RemoveAsync(_studio, _nikos.Id, [MembershipRole.Admin, MembershipRole.Teacher], _nikos.Id);
        Assert.Equal(OnlyAdmin("You're"), both.Error);
        Assert.Equal(MembershipStatus.Active, StatusOf(_nikos, _studio, MembershipRole.Teacher));

        ServiceResult teacher = await _memberships.RemoveAsync(_studio, _nikos.Id, [MembershipRole.Teacher], _nikos.Id);
        Assert.True(teacher.Succeeded, teacher.Error);
        Assert.Equal("You're no longer a teacher at Studio.", teacher.Message);
        Assert.Equal(MembershipStatus.Active, StatusOf(_nikos, _studio, MembershipRole.Admin));
    }

    [Fact]
    public async Task ThePreview_SaysWhenTheyAreTheLastAdmin()
    {
        Assert.True((await _memberships.PreviewRemovalAsync(_studio, _nikos.Id))!.LastAdmin);
        Assert.False((await _memberships.PreviewRemovalAsync(_atelier, _kostas.Id))!.LastAdmin);
        Assert.Equal([MembershipRole.Admin, MembershipRole.Teacher], (await _memberships.PreviewRemovalAsync(_atelier, _kostas.Id))!.Roles);
    }

    // Two admins removing each other at the same moment: whichever goes first stands; the other, no longer an admin,
    // is refused once it holds the lock. Never zero admins. The race runs after the slower one's checks, just before
    // its transaction starts.
    [Theory]
    [InlineData("alpha removes beta first")]
    [InlineData("beta removes alpha first")]
    public async Task TwoAdminsRemovingEachOther_OneAdminAlwaysRemains(string order)
    {
        bool alphaFirst = order.StartsWith("alpha");
        (ApplicationUser first, ApplicationUser second) = alphaFirst ? (_alpha, _beta) : (_beta, _alpha);
        await using SecretariArtDbContext firstDb = NewContext();
        MembershipService quicker = Service(firstDb, TestEmail.Sender());
        await using SecretariArtDbContext secondDb = NewContext(new RaceBeforeTransaction(async () =>
            Assert.True((await quicker.RemoveAsync(_duo, second.Id, [MembershipRole.Admin], first.Id)).Succeeded)));
        CapturedEmails slowerEmails = TestEmail.Sender();
        MembershipService slower = Service(secondDb, slowerEmails);

        ServiceResult result = await slower.RemoveAsync(_duo, first.Id, [MembershipRole.Admin], second.Id);

        Assert.False(result.Succeeded);
        // The quicker removal took the slower one's own admin role: it stops there.
        Assert.Equal("You're no longer an admin here.", result.Error);
        Assert.Equal(1, ActiveAdmins(_duo));
        Assert.Equal(MembershipStatus.Active, StatusOf(first, _duo, MembershipRole.Admin));
        Assert.Equal(MembershipStatus.Removed, StatusOf(second, _duo, MembershipRole.Admin));
        // Only the removal that stood told anyone.
        Assert.Single(NotificationsOf(second));
        Assert.Empty(NotificationsOf(first));
        Assert.Empty(slowerEmails.All);
    }

    // Two admins each removing themselves at the same moment: neither is stopped for not being an admin, so it's the
    // last-admin check that refuses the slower one. Never zero admins.
    [Theory]
    [InlineData("alpha first")]
    [InlineData("beta first")]
    public async Task TwoAdminsRemovingThemselves_OneAdminAlwaysRemains(string order)
    {
        (ApplicationUser first, ApplicationUser second) = order.StartsWith("alpha") ? (_alpha, _beta) : (_beta, _alpha);
        await using SecretariArtDbContext firstDb = NewContext();
        MembershipService quicker = Service(firstDb, TestEmail.Sender());
        await using SecretariArtDbContext secondDb = NewContext(new RaceBeforeTransaction(async () =>
            Assert.True((await quicker.RemoveAsync(_duo, first.Id, [MembershipRole.Admin], first.Id)).Succeeded)));

        ServiceResult result = await Service(secondDb, TestEmail.Sender()).RemoveAsync(_duo, second.Id, [MembershipRole.Admin], second.Id);

        Assert.Equal(OnlyAdmin("You're"), result.Error);
        Assert.Equal(1, ActiveAdmins(_duo));
        Assert.Equal(MembershipStatus.Active, StatusOf(second, _duo, MembershipRole.Admin));
    }

    // An admin removed a moment ago (their page still open) can't finish one last removal of someone else.
    [Fact]
    public async Task AnAdminRemovedJustBefore_CannotRemoveAnyoneElse()
    {
        Assert.True((await _memberships.RemoveAsync(_atelier, _anna.Id, [MembershipRole.Admin], _eleni.Id)).Succeeded);

        ServiceResult result = await _memberships.RemoveAsync(_atelier, _kostas.Id, [MembershipRole.Admin], _anna.Id);

        Assert.Equal("You're no longer an admin here.", result.Error);
        Assert.Equal(MembershipStatus.Active, StatusOf(_kostas, _atelier, MembershipRole.Admin));
        Assert.DoesNotContain(NotificationsOf(_kostas), n => n.Text.Contains("no longer"));
    }

    // Admin and Teacher ticked; another admin removes only the Teacher role at the same moment. The claim gets the
    // Admin row alone, so the whole removal undoes, and says which role went: not "the only admin" (there are three).
    [Fact]
    public async Task TheTeacherRoleRemovedAtTheSameMoment_SaysItWasAlreadyRemoved()
    {
        await using SecretariArtDbContext otherDb = NewContext();
        MembershipService other = Service(otherDb, TestEmail.Sender());
        await using SecretariArtDbContext slowerDb = NewContext(new RaceBeforeTransaction(async () =>
            Assert.True((await other.RemoveAsync(_atelier, _kostas.Id, [MembershipRole.Teacher], _anna.Id)).Succeeded)));

        ServiceResult result = await Service(slowerDb, TestEmail.Sender())
            .RemoveAsync(_atelier, _kostas.Id, [MembershipRole.Admin, MembershipRole.Teacher], _eleni.Id);

        Assert.Equal("kostas Test was already removed as a teacher.", result.Error);
        Assert.Equal(MembershipStatus.Active, StatusOf(_kostas, _atelier, MembershipRole.Admin));
        Assert.Empty(NotificationsOf(_anna));
    }

    [Fact]
    public async Task ThreeRoles_AreListedWithCommas_InTheMessageBellAndEmail()
    {
        ApplicationUser zoe = AddUser("zoe");
        Member(zoe, _atelier, MembershipRole.Admin);
        Member(zoe, _atelier, MembershipRole.Teacher);
        Member(zoe, _atelier, MembershipRole.Student);

        ServiceResult result = await _memberships.RemoveAsync(_atelier, zoe.Id,
            [MembershipRole.Student, MembershipRole.Admin, MembershipRole.Teacher], _eleni.Id);

        Assert.Equal("zoe Test is no longer an admin, teacher and student here.", result.Message);
        Assert.Equal("Atelier: you're no longer an admin, teacher and student there.", Assert.Single(NotificationsOf(zoe)).Text);
        EmailMessage email = Assert.Single(_emails.To(zoe.Email!));
        Assert.Equal("You're no longer an admin, teacher and student at Atelier", email.Subject);
        Assert.Contains("You're no longer an admin, teacher and student at Atelier.", email.Body);
        Assert.Equal("Atelier: eleni Test removed zoe Test as an admin, teacher and student.", Assert.Single(NotificationsOf(_anna)).Text);
    }

    // Giving up your own admin role, you can't open the course pages: the others choose the new teacher, and their
    // bell counts the groups.
    [Fact]
    public async Task RemovingYourselfAsAdminAndTeacher_LeavesTheGroupsToTheOtherAdmins()
    {
        ServiceResult result = await _memberships.RemoveAsync(_atelier, _kostas.Id, [MembershipRole.Admin, MembershipRole.Teacher], _kostas.Id);

        Assert.Equal("You're no longer an admin and teacher at Atelier. 1 group has no teacher now: the other admins will choose a new one.", result.Message);
        Assert.Equal("Atelier: kostas Test removed themselves as an admin and teacher. 1 group has no teacher now.",
            Assert.Single(NotificationsOf(_eleni)).Text);
    }

    // The rule holds in the claim itself, not only in the check before it: here the other admin goes between that
    // check and the claim (on SQL Server the lock makes this impossible; the claim is the second guard).
    [Fact]
    public async Task TheOtherAdminGoneJustBeforeTheClaim_TheClaimRefuses()
    {
        int alphaRow = _db.Memberships.Single(m => m.UserId == _alpha.Id && m.OrganizationId == _duo).Id;
        await using SecretariArtDbContext racing = NewContext(new RaceBeforeCommand("RemovedById", async (DbCommand claim) =>
        {
            await using DbCommand other = claim.Connection!.CreateCommand();
            other.Transaction = claim.Transaction;
            other.CommandText = $"UPDATE \"Memberships\" SET \"Status\" = 'Removed' WHERE \"Id\" = {alphaRow}";
            Assert.Equal(1, await other.ExecuteNonQueryAsync());
        }));
        CapturedEmails emails = TestEmail.Sender();

        ServiceResult result = await Service(racing, emails).RemoveAsync(_duo, _beta.Id, [MembershipRole.Admin], _alpha.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(OnlyAdmin("beta Test is"), result.Error);
        Assert.Equal(MembershipStatus.Active, StatusOf(_beta, _duo, MembershipRole.Admin));
        Assert.Empty(_db.Notifications.AsNoTracking());
        Assert.Empty(emails.All);
    }
}
