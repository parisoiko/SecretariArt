using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.Tests.Integration;

namespace SecretariArt.Tests.Services;

// B6 step 6: MembershipService.MakeAdminAsync, and who decided each membership (DecidedById). Two schools: at the
// Atelier, two admins (the admin, who acts in these tests, and Anna), a former admin (removed), Petros (teacher) and Maria
// (teacher and student); at the Studio, its admin Nikos and Elena (teacher), who is nobody at the Atelier.
public sealed class MakeAdminTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly MembershipService _memberships;

    private readonly ApplicationUser _admin;
    private readonly ApplicationUser _petros;
    private readonly ApplicationUser _maria;
    private readonly ApplicationUser _elena;
    private readonly ApplicationUser _anna;
    private readonly ApplicationUser _former;
    private readonly ApplicationUser _nikos;
    private readonly int _atelier;
    private readonly int _studio;

    public MakeAdminTests()
    {
        _connection.Open();
        _db = NewContext();
        _db.Database.EnsureCreated();
        _memberships = Service(_db);

        _admin = AddUser("admin");
        _petros = AddUser("petros");
        _maria = AddUser("maria");
        _elena = AddUser("elena");
        _anna = AddUser("anna");
        _former = AddUser("former");
        _nikos = AddUser("nikos");
        _atelier = AddOrganization("Atelier");
        _studio = AddOrganization("Studio");
        Member(_admin, _atelier, MembershipRole.Admin);
        Member(_petros, _atelier, MembershipRole.Teacher);
        Member(_maria, _atelier, MembershipRole.Teacher);
        Member(_maria, _atelier, MembershipRole.Student);
        Member(_elena, _studio, MembershipRole.Teacher);
        Member(_anna, _atelier, MembershipRole.Admin);
        Member(_former, _atelier, MembershipRole.Admin, MembershipStatus.Removed);
        Member(_nikos, _studio, MembershipRole.Admin);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private SecretariArtDbContext NewContext(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).AddInterceptors(interceptors).Options);

    private MembershipService Service(SecretariArtDbContext db)
    {
        var notifications = TestEmail.Notifications(db, _clock);
        return new MembershipService(db, _clock, notifications, new BillingService(db, notifications, _clock, TestText.Payments),
            TestEmail.Settings(), TestText.Account, TestText.Admin);
    }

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
            Name = name, City = "Athens", ContactEmail = "x@test.example", Status = OrganizationStatus.Active,
            InviteCode = name.ToUpperInvariant() + "1", RequestedById = _admin.Id,
        };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        return organization.Id;
    }

    private Membership Member(ApplicationUser user, int organizationId, MembershipRole role, MembershipStatus status = MembershipStatus.Active)
    {
        var membership = new Membership { UserId = user.Id, OrganizationId = organizationId, Role = role, Status = status };
        _db.Memberships.Add(membership);
        _db.SaveChanges();
        return membership;
    }

    private List<Membership> RowsOf(ApplicationUser user, int organizationId) =>
        _db.Memberships.AsNoTracking().Where(m => m.UserId == user.Id && m.OrganizationId == organizationId).ToList();

    private List<Notification> NotificationsOf(ApplicationUser user) =>
        _db.Notifications.AsNoTracking().Where(n => n.UserId == user.Id).ToList();

    [Fact]
    public async Task ATeacher_BecomesAnAdminAtOnce_KeepsTheirRole_AndIsToldOnTheirBell()
    {
        ServiceResult result = await _memberships.MakeAdminAsync(_atelier, _petros.Id, _admin.Id);

        Assert.True(result.Succeeded);
        Assert.Equal("petros Test is now an admin here, and stays a teacher.", result.Message);
        Membership admin = Assert.Single(RowsOf(_petros, _atelier), m => m.Role == MembershipRole.Admin);
        DateTime now = _clock.GetUtcNow().UtcDateTime;
        Assert.Equal((MembershipStatus.Active, now, (DateTime?)now), (admin.Status, admin.RequestedAt, admin.DecidedAt));
        Assert.Equal(_admin.Id, admin.DecidedById);
        Assert.Equal(MembershipStatus.Active, RowsOf(_petros, _atelier).Single(m => m.Role == MembershipRole.Teacher).Status);
        Assert.True(await _memberships.IsActiveAdminAsync(_petros.Id, _atelier));
        Assert.False(await _memberships.IsActiveAdminAsync(_petros.Id, _studio));

        Notification bell = Assert.Single(NotificationsOf(_petros));
        Assert.Equal("Atelier: you're now an admin there. You can manage its members, courses, timetable and payments.", bell.Text);
        Assert.Equal($"/admin/{_atelier}/members", bell.Url);
        Assert.Equal(_atelier, bell.OrganizationId);
    }

    [Fact]
    public async Task TheSchoolsOtherAdminsAreTold_NotTheOneWhoDidIt_NorAnyoneElsewhere()
    {
        Assert.True((await _memberships.MakeAdminAsync(_atelier, _petros.Id, _admin.Id)).Succeeded);

        Notification told = Assert.Single(NotificationsOf(_anna));
        Assert.Equal("Atelier: admin Test made petros Test an admin.", told.Text);
        Assert.Equal(($"/admin/{_atelier}/members", _atelier), (told.Url, told.OrganizationId));
        // The admin who did it knows; a removed admin and another school's admin hear nothing.
        Assert.Empty(NotificationsOf(_admin));
        Assert.Empty(NotificationsOf(_former));
        Assert.Empty(NotificationsOf(_nikos));
        // The new admin gets their own message only.
        Assert.Single(NotificationsOf(_petros));
    }

    [Fact]
    public async Task ATeacherAndStudent_KeepsBoth()
    {
        ServiceResult result = await _memberships.MakeAdminAsync(_atelier, _maria.Id, _admin.Id);

        Assert.Equal("maria Test is now an admin here, and stays a teacher and student.", result.Message);
        Assert.Equal(3, RowsOf(_maria, _atelier).Count(m => m.Status == MembershipStatus.Active));
    }

    [Fact]
    public async Task AnAdminAlready_IsRefused_AndNotToldAgain()
    {
        Assert.True((await _memberships.MakeAdminAsync(_atelier, _petros.Id, _admin.Id)).Succeeded);

        ServiceResult again = await _memberships.MakeAdminAsync(_atelier, _petros.Id, _admin.Id);

        Assert.False(again.Succeeded);
        Assert.Equal("petros Test is already an admin here.", again.Error);
        Assert.Single(RowsOf(_petros, _atelier), m => m.Role == MembershipRole.Admin);
        Assert.Single(NotificationsOf(_petros));
    }

    [Fact]
    public async Task AnotherOrganisationsMember_IsNotFound_AndNothingChanges()
    {
        ServiceResult result = await _memberships.MakeAdminAsync(_atelier, _elena.Id, _admin.Id);

        Assert.False(result.Succeeded);
        // The same answer as for nobody at all: nothing about the Studio or her name.
        Assert.Equal("We couldn't find that person here.", result.Error);
        Assert.Equal("We couldn't find that person here.", (await _memberships.MakeAdminAsync(_atelier, "nobody", _admin.Id)).Error);
        Assert.Empty(RowsOf(_elena, _atelier));
        Assert.Empty(NotificationsOf(_elena));
    }

    [Theory]
    [InlineData(MembershipStatus.Pending)]
    [InlineData(MembershipStatus.Rejected)]
    [InlineData(MembershipStatus.Removed)]
    public async Task SomeoneWhoIsntAnApprovedTeacherOrStudentHere_IsRefused(MembershipStatus status)
    {
        ApplicationUser katerina = AddUser("katerina");
        Member(katerina, _atelier, MembershipRole.Student, status);

        ServiceResult result = await _memberships.MakeAdminAsync(_atelier, katerina.Id, _admin.Id);

        Assert.False(result.Succeeded);
        Assert.Equal("katerina Test isn't a teacher or student here.", result.Error);
        Assert.DoesNotContain(RowsOf(katerina, _atelier), m => m.Role == MembershipRole.Admin);
        Assert.Empty(NotificationsOf(katerina));
    }

    [Theory]
    [InlineData(MembershipStatus.Removed)]
    [InlineData(MembershipStatus.Rejected)]
    [InlineData(MembershipStatus.Pending)]
    public async Task AnEarlierAdminRow_IsReused_NotDuplicated(MembershipStatus status)
    {
        Membership old = Member(_petros, _atelier, MembershipRole.Admin, status);
        DateTime removedAt = new(2026, 1, 5, 10, 0, 0, DateTimeKind.Utc);
        _db.Memberships.Where(m => m.Id == old.Id).ExecuteUpdate(set => set.SetProperty(m => m.RemovedAt, removedAt));

        ServiceResult result = await _memberships.MakeAdminAsync(_atelier, _petros.Id, _admin.Id);

        Assert.True(result.Succeeded);
        Membership admin = Assert.Single(RowsOf(_petros, _atelier), m => m.Role == MembershipRole.Admin);
        Assert.Equal(old.Id, admin.Id);
        Assert.Equal((MembershipStatus.Active, (DateTime?)_clock.GetUtcNow().UtcDateTime), (admin.Status, admin.DecidedAt));
        Assert.Equal(_admin.Id, admin.DecidedById);
        // History stays, as when a request is approved.
        Assert.Equal(removedAt, admin.RemovedAt);
        Assert.Single(NotificationsOf(_petros));
    }

    [Fact]
    public async Task TwoAdminsAtOnce_OneRow_OneNotification_AndTheSecondIsToldTheyreAlreadyAnAdmin()
    {
        // The other admin's click lands after this one's checks, just before it saves.
        MembershipService other = Service(NewContext());
        await using SecretariArtDbContext slowerDb = NewContext(new RaceBeforeTransaction(async () =>
            Assert.True((await other.MakeAdminAsync(_atelier, _petros.Id, _admin.Id)).Succeeded)));
        MembershipService slower = Service(slowerDb);

        ServiceResult result = await slower.MakeAdminAsync(_atelier, _petros.Id, _admin.Id);

        Assert.False(result.Succeeded);
        Assert.Equal("petros Test is already an admin here.", result.Error);
        Assert.Single(RowsOf(_petros, _atelier), m => m.Role == MembershipRole.Admin && m.Status == MembershipStatus.Active);
        Assert.Single(NotificationsOf(_petros));
        Assert.Single(NotificationsOf(_anna));
        // Nothing of the refused attempt is left waiting in its context for a later save.
        Assert.Empty(slowerDb.ChangeTracker.Entries());
    }

    [Fact]
    public async Task AnyOtherSaveError_IsThrown_NotTakenForAnotherAdminsClick()
    {
        await using SecretariArtDbContext failingDb = NewContext(new FailingSave());

        await Assert.ThrowsAsync<DbUpdateException>(() => Service(failingDb).MakeAdminAsync(_atelier, _petros.Id, _admin.Id));

        Assert.DoesNotContain(RowsOf(_petros, _atelier), m => m.Role == MembershipRole.Admin);
        Assert.Empty(NotificationsOf(_petros));
    }

    // A save that fails for a reason other than the unique index (a lost connection, say).
    private sealed class FailingSave : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("The connection was lost.");
    }

    [Fact]
    public async Task TwoAdminsAtOnce_ReusingAnOldRow_OnlyOneGoesAhead()
    {
        Member(_petros, _atelier, MembershipRole.Admin, MembershipStatus.Removed);
        MembershipService other = Service(NewContext());
        await using SecretariArtDbContext slowerDb = NewContext(new RaceBeforeTransaction(async () =>
            Assert.True((await other.MakeAdminAsync(_atelier, _petros.Id, _admin.Id)).Succeeded)));

        ServiceResult result = await Service(slowerDb).MakeAdminAsync(_atelier, _petros.Id, _admin.Id);

        Assert.Equal("petros Test is already an admin here.", result.Error);
        Assert.Single(RowsOf(_petros, _atelier), m => m.Role == MembershipRole.Admin && m.Status == MembershipStatus.Active);
        Assert.Single(NotificationsOf(_petros));
    }

    [Fact]
    public async Task HeldRoles_AreThisOrganisationsApprovedOnes_InRoleOrder()
    {
        ApplicationUser katerina = AddUser("katerina");
        Member(katerina, _atelier, MembershipRole.Student, MembershipStatus.Pending);

        Assert.Equal([MembershipRole.Teacher, MembershipRole.Student],
            (await _memberships.GetHeldRolesAsync(_atelier, _maria.Id)).Select(m => m.Role));
        Assert.Empty(await _memberships.GetHeldRolesAsync(_atelier, _elena.Id));
        Assert.Empty(await _memberships.GetHeldRolesAsync(_atelier, katerina.Id));
    }

    // ---- Who decided (DecidedById) ----

    private async Task<Membership> RequestAsync(ApplicationUser user, MembershipRole role)
    {
        Assert.True((await _memberships.JoinAsync(user.Id, "ATELIER1", role)).Succeeded);
        return _db.Memberships.AsNoTracking().Single(m => m.UserId == user.Id && m.OrganizationId == _atelier && m.Role == role);
    }

    private Membership Reload(Membership membership) => _db.Memberships.AsNoTracking().Single(m => m.Id == membership.Id);

    [Fact]
    public async Task ApprovingAndRejecting_RecordWhoDecided()
    {
        Membership approved = await RequestAsync(AddUser("vasso"), MembershipRole.Student);
        Membership rejected = await RequestAsync(AddUser("lena"), MembershipRole.Student);
        Assert.Null(approved.DecidedById);

        Assert.True((await _memberships.ApproveAsync(_atelier, approved.Id, _anna.Id)).Succeeded);
        Assert.True((await _memberships.RejectAsync(_atelier, rejected.Id, "Full", _admin.Id)).Succeeded);

        Assert.Equal(_anna.Id, Reload(approved).DecidedById);
        Assert.Equal(_admin.Id, Reload(rejected).DecidedById);
        // Approving after all: the latest decision is the one recorded.
        Assert.True((await _memberships.ApproveAsync(_atelier, rejected.Id, _anna.Id)).Succeeded);
        Assert.Equal(_anna.Id, Reload(rejected).DecidedById);
    }

    [Fact]
    public async Task AskingAgainAfterATurnDown_KeepsWhoTurnedItDown_ButAfterARemovalForgetsWhoApproved()
    {
        ApplicationUser lena = AddUser("lena");
        Membership request = await RequestAsync(lena, MembershipRole.Student);
        Assert.True((await _memberships.RejectAsync(_atelier, request.Id, "Full", _anna.Id)).Succeeded);
        _clock.Advance(RejectionReasons.RejoinWait + TimeSpan.FromMinutes(1));

        Assert.Equal(request.Id, (await RequestAsync(lena, MembershipRole.Student)).Id);
        Assert.Equal((MembershipStatus.Pending, _anna.Id), (Reload(request).Status, Reload(request).DecidedById));

        Assert.True((await _memberships.ApproveAsync(_atelier, request.Id, _admin.Id)).Succeeded);
        Assert.True((await _memberships.RemoveAsync(_atelier, lena.Id, [MembershipRole.Student], _admin.Id)).Succeeded);
        await RequestAsync(lena, MembershipRole.Student);
        // Who approved her last time says nothing about this request; the earlier turn-down's date and reason stay.
        Assert.Equal((MembershipStatus.Pending, (string?)null), (Reload(request).Status, Reload(request).DecidedById));
    }
}
