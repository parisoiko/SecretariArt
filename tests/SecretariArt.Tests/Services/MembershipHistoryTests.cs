using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SecretariArt.Data;
using MembershipEventsMigration = SecretariArt.Data.Migrations.MembershipEvents;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// Membership history, step 3 (plan docs/plans/2026-12-28-membership-history-and-cleanup.md, part B): every change to a
// membership records one event per role, with who and when, in the same save as the change; a change refused or lost to
// a race records nothing. Athens: admins Eleni and Anna; Patras: admin Nikos. Katerina, Petros and Maria come and go.
public sealed class MembershipHistoryTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly MembershipService _memberships;
    private readonly OrganizationService _organizations;
    private readonly ApplicationUser _eleni, _anna, _nikos, _katerina, _petros, _maria;
    private readonly Organization _athens, _patras;

    public MembershipHistoryTests()
    {
        _connection.Open();
        _db = Context();
        _db.Database.EnsureCreated();
        (_memberships, _organizations) = Services(_db);

        _eleni = AddUser("Eleni");
        _anna = AddUser("Anna");
        _nikos = AddUser("Nikos");
        _katerina = AddUser("Katerina");
        _petros = AddUser("Petros");
        _maria = AddUser("Maria");
        _athens = AddOrganization("Athens Drama School", "ATHENS26", _eleni);
        _patras = AddOrganization("Patras Dance Studio", "PATRAS26", _nikos);
        AddRole(_eleni, _athens, MembershipRole.Admin);
        AddRole(_anna, _athens, MembershipRole.Admin);
        AddRole(_nikos, _patras, MembershipRole.Admin);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private SecretariArtDbContext Context(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).AddInterceptors(interceptors).Options);

    private (MembershipService, OrganizationService) Services(SecretariArtDbContext db)
    {
        NotificationService notifications = TestEmail.Notifications(db, _clock);
        return (new MembershipService(db, _clock, notifications, new BillingService(db, notifications, _clock, TestText.Payments), TestEmail.Settings(), TestText.Account, TestText.Admin),
                new OrganizationService(db, new InviteCodeGenerator(), _clock, notifications, TestEmail.Outbox(db, _clock), TestText.Account, TestText.Admin));
    }

    private ApplicationUser AddUser(string name)
    {
        string email = $"{name.ToLowerInvariant()}@test.example";
        var user = new ApplicationUser { EmailConfirmed = true, UserName = email, Email = email, FirstName = name, LastName = "Test" };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private Organization AddOrganization(string name, string code, ApplicationUser requester)
    {
        var organization = new Organization
        {
            Name = name, City = "Athens", ContactEmail = "office@test.example", Status = OrganizationStatus.Active, InviteCode = code,
            RequestedById = requester.Id,
        };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        return organization;
    }

    private Membership AddRole(ApplicationUser user, Organization organization, MembershipRole role, MembershipStatus status = MembershipStatus.Active)
    {
        var membership = new Membership { UserId = user.Id, OrganizationId = organization.Id, Role = role, Status = status };
        _db.Memberships.Add(membership);
        _db.SaveChanges();
        return membership;
    }

    private Membership MembershipOf(ApplicationUser user, Organization organization, MembershipRole role) =>
        _db.Memberships.AsNoTracking().Single(m => m.UserId == user.Id && m.OrganizationId == organization.Id && m.Role == role);

    // A person's events at one school, in the order the pages will read them back (At, then Id).
    private List<MembershipEvent> EventsOf(ApplicationUser user, Organization organization) =>
        _db.MembershipEvents.AsNoTracking().Where(e => e.OrganizationId == organization.Id && e.UserId == user.Id)
            .OrderBy(e => e.At).ThenBy(e => e.Id).ToList();

    private List<MembershipEvent> AllEvents() => _db.MembershipEvents.AsNoTracking().OrderBy(e => e.Id).ToList();

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private async Task<Membership> ApprovedAsync(ApplicationUser user, Organization organization, MembershipRole role)
    {
        Assert.True((await _memberships.JoinAsync(user.Id, organization.InviteCode!, role)).Succeeded);
        Membership membership = MembershipOf(user, organization, role);
        Assert.True((await _memberships.ApproveAsync(organization.Id, membership.Id, _eleni.Id)).Succeeded);
        return membership;
    }

    // ---- Each change, one event ----

    [Fact]
    public async Task Joining_RecordsAsked_ByThePerson_WithTheRowsFacts()
    {
        Assert.True((await _memberships.JoinAsync(_katerina.Id, "athens26", MembershipRole.Student)).Succeeded);

        MembershipEvent asked = Assert.Single(AllEvents());
        Membership membership = MembershipOf(_katerina, _athens, MembershipRole.Student);
        Assert.Equal(
            (_athens.Id, membership.Id, _katerina.Id, MembershipRole.Student, MembershipEventKind.Asked, Now, _katerina.Id, (string?)null, false),
            (asked.OrganizationId, asked.MembershipId, asked.UserId, asked.Role, asked.Kind, asked.At, asked.ById, asked.Reason, asked.FromBefore));
    }

    [Fact]
    public async Task Approving_RecordsApproved_ByTheAdmin()
    {
        Assert.True((await _memberships.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);
        _clock.Advance(TimeSpan.FromHours(2));

        Assert.True((await _memberships.ApproveAsync(_athens.Id, MembershipOf(_katerina, _athens, MembershipRole.Student).Id, _anna.Id)).Succeeded);

        Assert.Equal(
            [(MembershipEventKind.Asked, _katerina.Id), (MembershipEventKind.Approved, _anna.Id)],
            EventsOf(_katerina, _athens).Select(e => (e.Kind, e.ById)));
        Assert.Equal(Now, EventsOf(_katerina, _athens)[1].At);
    }

    // Owner, Q5: each turn-down keeps its own reason; the membership row keeps only the latest.
    [Fact]
    public async Task TwoTurnDowns_KeepBothReasons_AndTheAskingAgainBetween()
    {
        Assert.True((await _memberships.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);
        int request = MembershipOf(_katerina, _athens, MembershipRole.Student).Id;
        Assert.True((await _memberships.RejectAsync(_athens.Id, request, " Classes are full. ", _eleni.Id)).Succeeded);
        _clock.Advance(RejectionReasons.RejoinWait);
        Assert.True((await _memberships.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);
        Assert.True((await _memberships.RejectAsync(_athens.Id, request, "Still full, sorry.", _anna.Id)).Succeeded);

        Assert.Equal(
            [
                (MembershipEventKind.Asked, _katerina.Id, (string?)null),
                (MembershipEventKind.TurnedDown, _eleni.Id, "Classes are full."),
                (MembershipEventKind.AskedAgainAfterTurnDown, _katerina.Id, null),
                (MembershipEventKind.TurnedDown, _anna.Id, "Still full, sorry."),
            ],
            EventsOf(_katerina, _athens).Select(e => (e.Kind, e.ById, e.Reason)));
        Assert.Equal("Still full, sorry.", MembershipOf(_katerina, _athens, MembershipRole.Student).RejectionReason);
    }

    // Removed in October, back in December: the old removal stays in the history, though the row is re-opened.
    [Fact]
    public async Task ComingBackAfterARemoval_KeepsTheOldRemovedEvent()
    {
        Membership teacher = await ApprovedAsync(_petros, _athens, MembershipRole.Teacher);
        _clock.Advance(TimeSpan.FromDays(40));
        DateTime removedAt = Now;
        Assert.True((await _memberships.RemoveAsync(_athens.Id, _petros.Id, [MembershipRole.Teacher], _eleni.Id)).Succeeded);
        _clock.Advance(TimeSpan.FromDays(50));
        Assert.True((await _memberships.JoinAsync(_petros.Id, "ATHENS26", MembershipRole.Teacher)).Succeeded);
        Assert.True((await _memberships.ApproveAsync(_athens.Id, teacher.Id, _anna.Id)).Succeeded);

        List<MembershipEvent> events = EventsOf(_petros, _athens);
        Assert.Equal(
            [
                (MembershipEventKind.Asked, _petros.Id),
                (MembershipEventKind.Approved, _eleni.Id),
                (MembershipEventKind.Removed, _eleni.Id),
                (MembershipEventKind.AskedAgainAfterRemoval, _petros.Id),
                (MembershipEventKind.Approved, _anna.Id),
            ],
            events.Select(e => (e.Kind, e.ById)));
        Assert.Equal(removedAt, events[2].At);
        Assert.All(events, e => Assert.Equal((teacher.Id, MembershipRole.Teacher), (e.MembershipId, e.Role)));
        // Asking again after a removal still forgets who approved them before, on the row.
        Assert.Equal(_anna.Id, MembershipOf(_petros, _athens, MembershipRole.Teacher).DecidedById);
    }

    [Fact]
    public async Task RemovingSeveralRoles_RecordsOneEventPerRole()
    {
        Membership teacher = await ApprovedAsync(_maria, _athens, MembershipRole.Teacher);
        Membership student = await ApprovedAsync(_maria, _athens, MembershipRole.Student);

        Assert.True((await _memberships.RemoveAsync(_athens.Id, _maria.Id, [MembershipRole.Teacher, MembershipRole.Student], _anna.Id)).Succeeded);

        var removals = EventsOf(_maria, _athens).Where(e => e.Kind == MembershipEventKind.Removed).OrderBy(e => e.MembershipId).ToList();
        Assert.Equal(
            new[] { (teacher.Id, MembershipRole.Teacher), (student.Id, MembershipRole.Student) }.OrderBy(r => r.Item1),
            removals.Select(e => (e.MembershipId, e.Role)));
        Assert.All(removals, e => Assert.Equal((_anna.Id, Now), (e.ById, e.At)));
    }

    [Fact]
    public async Task AnAdminGivingUpTheirOwnRole_IsRecordedAsByThemselves()
    {
        Assert.True((await _memberships.RemoveAsync(_athens.Id, _anna.Id, [MembershipRole.Admin], _anna.Id)).Succeeded);

        MembershipEvent removed = Assert.Single(EventsOf(_anna, _athens));
        Assert.Equal((MembershipEventKind.Removed, MembershipRole.Admin, _anna.Id), (removed.Kind, removed.Role, removed.ById));
    }

    [Fact]
    public async Task MakingAnAdmin_RecordsMadeAdmin_OnTheNewRow_OrOnTheOldOneReused()
    {
        await ApprovedAsync(_petros, _athens, MembershipRole.Teacher);
        await ApprovedAsync(_maria, _athens, MembershipRole.Teacher);
        Membership oldAdminRow = AddRole(_maria, _athens, MembershipRole.Admin, MembershipStatus.Removed);

        Assert.True((await _memberships.MakeAdminAsync(_athens.Id, _petros.Id, _eleni.Id)).Succeeded);
        Assert.True((await _memberships.MakeAdminAsync(_athens.Id, _maria.Id, _anna.Id)).Succeeded);

        MembershipEvent petros = Assert.Single(EventsOf(_petros, _athens), e => e.Role == MembershipRole.Admin);
        Assert.Equal((MembershipEventKind.MadeAdmin, MembershipOf(_petros, _athens, MembershipRole.Admin).Id, _eleni.Id, Now),
            (petros.Kind, petros.MembershipId, petros.ById, petros.At));
        MembershipEvent maria = Assert.Single(EventsOf(_maria, _athens), e => e.Role == MembershipRole.Admin);
        Assert.Equal((MembershipEventKind.MadeAdmin, oldAdminRow.Id, _anna.Id), (maria.Kind, maria.MembershipId, maria.ById));
    }

    // The platform approves a school: its requester becomes the first admin, recorded with nobody named (platform staff
    // aren't named to schools).
    [Fact]
    public async Task ApprovingASchool_RecordsItsFirstAdmin_WithNobodyAsDecider()
    {
        Assert.True((await _organizations.RequestAsync(_katerina.Id, new OrganizationRequest(
            "Volos Drama Lab", OrganizationType.DramaSchool, "Volos", "office@volos.example", null))).Succeeded);
        int volos = _db.Organizations.Single(o => o.Name == "Volos Drama Lab").Id;

        Assert.True((await _organizations.ApproveAsync(volos)).Succeeded);

        MembershipEvent first = Assert.Single(_db.MembershipEvents.AsNoTracking().Where(e => e.OrganizationId == volos));
        Membership admin = _db.Memberships.AsNoTracking().Single(m => m.OrganizationId == volos);
        Assert.Equal(
            (MembershipEventKind.FirstAdmin, admin.Id, _katerina.Id, MembershipRole.Admin, (string?)null, Now),
            (first.Kind, first.MembershipId, first.UserId, first.Role, first.ById, first.At));
    }

    [Fact]
    public async Task ATurnedDownSchool_RecordsNothing()
    {
        Assert.True((await _organizations.RequestAsync(_katerina.Id, new OrganizationRequest(
            "Volos Drama Lab", OrganizationType.DramaSchool, "Volos", "office@volos.example", null))).Succeeded);
        int volos = _db.Organizations.Single(o => o.Name == "Volos Drama Lab").Id;

        Assert.True((await _organizations.RejectAsync(volos, "Not an arts school.")).Succeeded);

        Assert.Empty(AllEvents());
    }

    // ---- Refused changes record nothing ----

    [Fact]
    public async Task RefusedChanges_RecordNothing()
    {
        Assert.True((await _memberships.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);
        int request = MembershipOf(_katerina, _athens, MembershipRole.Student).Id;
        await ApprovedAsync(_petros, _athens, MembershipRole.Teacher);
        int before = AllEvents().Count;

        Assert.False((await _memberships.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);
        Assert.False((await _memberships.JoinAsync(_maria.Id, "ATHENS26", MembershipRole.Admin)).Succeeded);
        Assert.False((await _memberships.RejectAsync(_athens.Id, request, "  ", _eleni.Id)).Succeeded);
        Assert.False((await _memberships.ApproveAsync(_patras.Id, request, _nikos.Id)).Succeeded);
        Assert.False((await _memberships.RemoveAsync(_athens.Id, _katerina.Id, [MembershipRole.Student], _eleni.Id)).Succeeded);
        Assert.False((await _memberships.MakeAdminAsync(_athens.Id, _katerina.Id, _eleni.Id)).Succeeded);
        Assert.False((await _memberships.MakeAdminAsync(_athens.Id, _eleni.Id, _anna.Id)).Succeeded);
        Assert.True((await _memberships.RemoveAsync(_athens.Id, _anna.Id, [MembershipRole.Admin], _anna.Id)).Succeeded);
        // Eleni is the last admin now.
        Assert.False((await _memberships.RemoveAsync(_athens.Id, _eleni.Id, [MembershipRole.Admin], _eleni.Id)).Succeeded);
        // Turned down: too soon to ask again.
        Assert.True((await _memberships.RejectAsync(_athens.Id, request, "Full", _eleni.Id)).Succeeded);
        Assert.False((await _memberships.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);

        Assert.Equal(
            [MembershipEventKind.Removed, MembershipEventKind.TurnedDown],
            AllEvents().Skip(before).Select(e => e.Kind));
    }

    // ---- Races: the loser records nothing ----

    // Two admins decide the same request at once: the other's decision is saved just before this one starts its
    // transaction. One decision, one event.
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task TwoAdminsDecidingAtOnce_RecordOneDecision(bool firstApproves, bool secondApproves)
    {
        Membership request = AddRole(_katerina, _athens, MembershipRole.Student, MembershipStatus.Pending);
        await using SecretariArtDbContext first = Context();
        await using SecretariArtDbContext second = Context(new RaceBeforeTransaction(async () =>
        {
            var (theFirst, _) = Services(first);
            Assert.True((firstApproves
                ? await theFirst.ApproveAsync(_athens.Id, request.Id, _anna.Id)
                : await theFirst.RejectAsync(_athens.Id, request.Id, "Full", _anna.Id)).Succeeded);
        }));
        var (theSecond, _) = Services(second);

        ServiceResult late = secondApproves
            ? await theSecond.ApproveAsync(_athens.Id, request.Id, _eleni.Id)
            : await theSecond.RejectAsync(_athens.Id, request.Id, "Also full", _eleni.Id);

        Assert.False(late.Succeeded);
        MembershipEvent decided = Assert.Single(EventsOf(_katerina, _athens));
        Assert.Equal(
            (firstApproves ? MembershipEventKind.Approved : MembershipEventKind.TurnedDown, _anna.Id, firstApproves ? null : "Full"),
            (decided.Kind, decided.ById, decided.Reason));
    }

    [Fact]
    public async Task TwoAdminsMakingTheSameAdminAtOnce_RecordOnce()
    {
        await ApprovedAsync(_petros, _athens, MembershipRole.Teacher);
        MembershipService other = Services(Context()).Item1;
        await using SecretariArtDbContext slowerDb = Context(new RaceBeforeTransaction(async () =>
            Assert.True((await other.MakeAdminAsync(_athens.Id, _petros.Id, _anna.Id)).Succeeded)));

        Assert.False((await Services(slowerDb).Item1.MakeAdminAsync(_athens.Id, _petros.Id, _eleni.Id)).Succeeded);

        MembershipEvent made = Assert.Single(EventsOf(_petros, _athens), e => e.Kind == MembershipEventKind.MadeAdmin);
        Assert.Equal(_anna.Id, made.ById);
    }

    [Fact]
    public async Task TwoAdminsReusingTheSameOldAdminRowAtOnce_RecordOnce()
    {
        await ApprovedAsync(_petros, _athens, MembershipRole.Teacher);
        Membership oldRow = AddRole(_petros, _athens, MembershipRole.Admin, MembershipStatus.Removed);
        MembershipService other = Services(Context()).Item1;
        await using SecretariArtDbContext slowerDb = Context(new RaceBeforeTransaction(async () =>
            Assert.True((await other.MakeAdminAsync(_athens.Id, _petros.Id, _anna.Id)).Succeeded)));

        Assert.False((await Services(slowerDb).Item1.MakeAdminAsync(_athens.Id, _petros.Id, _eleni.Id)).Succeeded);

        MembershipEvent made = Assert.Single(EventsOf(_petros, _athens), e => e.Kind == MembershipEventKind.MadeAdmin);
        Assert.Equal((oldRow.Id, _anna.Id), (made.MembershipId, made.ById));
    }

    // Two admins removing each other at once: one goes ahead (the other is the last admin then), one event.
    [Fact]
    public async Task TwoAdminsRemovingEachOtherAtOnce_RecordOneRemoval()
    {
        MembershipService other = Services(Context()).Item1;
        await using SecretariArtDbContext slowerDb = Context(new RaceBeforeTransaction(async () =>
            Assert.True((await other.RemoveAsync(_athens.Id, _eleni.Id, [MembershipRole.Admin], _anna.Id)).Succeeded)));

        Assert.False((await Services(slowerDb).Item1.RemoveAsync(_athens.Id, _anna.Id, [MembershipRole.Admin], _eleni.Id)).Succeeded);

        MembershipEvent removed = Assert.Single(AllEvents());
        Assert.Equal((MembershipEventKind.Removed, _eleni.Id, _anna.Id), (removed.Kind, removed.UserId, removed.ById));
    }

    // The same person asking again twice at once (a double click after a turn-down): the row is re-opened once, and one
    // "asked again" is recorded; the slower click is told they've asked already.
    [Fact]
    public async Task AskingAgainTwiceAtOnce_RecordsOnce()
    {
        Assert.True((await _memberships.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);
        int request = MembershipOf(_katerina, _athens, MembershipRole.Student).Id;
        Assert.True((await _memberships.RejectAsync(_athens.Id, request, "Full", _eleni.Id)).Succeeded);
        _clock.Advance(RejectionReasons.RejoinWait);
        MembershipService other = Services(Context()).Item1;
        await using SecretariArtDbContext slowerDb = Context(new RaceBeforeTransaction(async () =>
            Assert.True((await other.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded)));

        ServiceResult slower = await Services(slowerDb).Item1.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student);

        Assert.False(slower.Succeeded);
        Assert.Contains("already waiting for approval", slower.Error);
        Assert.Single(EventsOf(_katerina, _athens), e => e.Kind == MembershipEventKind.AskedAgainAfterTurnDown);
        Assert.Equal(MembershipStatus.Pending, MembershipOf(_katerina, _athens, MembershipRole.Student).Status);
    }

    // While she asks again, her request is turned down again elsewhere (asked again and turned down a moment earlier):
    // her click was for the turn-down she saw, so it re-opens nothing and records nothing.
    [Fact]
    public async Task AskingAgain_AfterATurnDownThatWasDecidedAgainMeanwhile_RecordsNothing()
    {
        Assert.True((await _memberships.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);
        int request = MembershipOf(_katerina, _athens, MembershipRole.Student).Id;
        Assert.True((await _memberships.RejectAsync(_athens.Id, request, "Full", _eleni.Id)).Succeeded);
        _clock.Advance(RejectionReasons.RejoinWait);
        DateTime later = Now.AddMinutes(1);
        await using SecretariArtDbContext slowerDb = Context(new RaceBeforeTransaction(async () =>
        {
            await using SecretariArtDbContext other = Context();
            await other.Memberships.Where(m => m.Id == request)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.LastRejectedAt, later).SetProperty(m => m.RejectionReason, "Still full"));
        }));
        int before = AllEvents().Count;

        Assert.False((await Services(slowerDb).Item1.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);

        Assert.Equal(before, AllEvents().Count);
        Assert.Equal(MembershipStatus.Rejected, MembershipOf(_katerina, _athens, MembershipRole.Student).Status);
    }

    // Asking again loses to another click that was approved at once: she's told she's in, not that she's waiting.
    [Fact]
    public async Task AskingAgain_LosingToARequestAlreadyApproved_SaysAlreadyAMember()
    {
        Assert.True((await _memberships.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);
        int request = MembershipOf(_katerina, _athens, MembershipRole.Student).Id;
        Assert.True((await _memberships.RejectAsync(_athens.Id, request, "Full", _eleni.Id)).Succeeded);
        _clock.Advance(RejectionReasons.RejoinWait);
        MembershipService other = Services(Context()).Item1;
        await using SecretariArtDbContext slowerDb = Context(new RaceBeforeTransaction(async () =>
        {
            Assert.True((await other.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);
            Assert.True((await other.ApproveAsync(_athens.Id, request, _eleni.Id)).Succeeded);
        }));

        ServiceResult slower = await Services(slowerDb).Item1.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student);

        Assert.Equal((false, "You're already a student at Athens Drama School."), (slower.Succeeded, slower.Error));
        Assert.Single(EventsOf(_katerina, _athens), e => e.Kind == MembershipEventKind.AskedAgainAfterTurnDown);
    }

    // A first request clicked twice at once: the unique index refuses the slower row, and its event with it; she's told
    // her request is waiting, not shown an error.
    [Fact]
    public async Task AFirstRequestClickedTwiceAtOnce_RecordsOnce_AndTheSlowerIsToldItsWaiting()
    {
        MembershipService other = Services(Context()).Item1;
        await using SecretariArtDbContext slowerDb = Context(new RaceBeforeSave(async _ =>
        {
            Assert.True((await other.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student)).Succeeded);
            return true;
        }));

        ServiceResult slower = await Services(slowerDb).Item1.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student);

        Assert.False(slower.Succeeded);
        Assert.Contains("already waiting for approval", slower.Error);
        MembershipEvent asked = Assert.Single(EventsOf(_katerina, _athens));
        Assert.Equal(MembershipEventKind.Asked, asked.Kind);
        Assert.Empty(slowerDb.ChangeTracker.Entries());
    }

    // Any other save error on a first request is thrown, not taken for another click.
    [Fact]
    public async Task AFirstRequestsOtherSaveError_IsThrown()
    {
        await using SecretariArtDbContext failingDb = Context(new FailingSave());

        await Assert.ThrowsAsync<DbUpdateException>(() => Services(failingDb).Item1.JoinAsync(_katerina.Id, "ATHENS26", MembershipRole.Student));

        Assert.Empty(AllEvents());
    }

    private sealed class FailingSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("The connection was lost.");
    }

    [Fact]
    public async Task TwoPlatformAdminsApprovingASchoolAtOnce_RecordOneFirstAdmin()
    {
        Assert.True((await _organizations.RequestAsync(_katerina.Id, new OrganizationRequest(
            "Volos Drama Lab", OrganizationType.DramaSchool, "Volos", "office@volos.example", null))).Succeeded);
        int volos = _db.Organizations.Single(o => o.Name == "Volos Drama Lab").Id;
        await using SecretariArtDbContext first = Context();
        await using SecretariArtDbContext second = Context(new RaceBeforeTransaction(async () =>
            Assert.True((await Services(first).Item2.ApproveAsync(volos)).Succeeded)));

        Assert.False((await Services(second).Item2.ApproveAsync(volos)).Succeeded);

        Assert.Single(_db.MembershipEvents.AsNoTracking().Where(e => e.OrganizationId == volos));
    }

    // ---- Each school's own ----

    // Dimitra-like: a teacher at Athens and a student at Patras. Each school's events carry that school, so a query by
    // the school from the route never reads the other's.
    [Fact]
    public async Task EachSchoolsEvents_CarryThatSchool_AndNeverTheOthers()
    {
        await ApprovedAsync(_maria, _athens, MembershipRole.Teacher);
        Assert.True((await _memberships.JoinAsync(_maria.Id, "PATRAS26", MembershipRole.Student)).Succeeded);
        Assert.True((await _memberships.ApproveAsync(_patras.Id, MembershipOf(_maria, _patras, MembershipRole.Student).Id, _nikos.Id)).Succeeded);

        Assert.Equal([MembershipRole.Teacher, MembershipRole.Teacher], EventsOf(_maria, _athens).Select(e => e.Role));
        Assert.Equal([MembershipRole.Student, MembershipRole.Student], EventsOf(_maria, _patras).Select(e => e.Role));
        Assert.DoesNotContain(EventsOf(_maria, _athens), e => e.ById == _nikos.Id);
        // Every event's school is its membership's.
        Assert.All(_db.MembershipEvents.AsNoTracking().Include(e => e.Membership).ToList(),
            e => Assert.Equal((e.Membership!.OrganizationId, e.Membership.UserId, e.Membership.Role), (e.OrganizationId, e.UserId, e.Role)));
    }

    // ---- What goes with what ----

    // Events go with their membership; a person or a school deleted takes them through it (NO ACTION on the direct
    // keys is checked after the cascade). Nothing in the app deletes these today; tests do.
    [Fact]
    public async Task EventsGoWithTheirMembership_AndWithAPersonOrSchoolDeleted()
    {
        await ApprovedAsync(_katerina, _athens, MembershipRole.Student);
        await ApprovedAsync(_petros, _patras, MembershipRole.Student);
        await ApprovedAsync(_petros, _athens, MembershipRole.Teacher);
        await ApprovedAsync(_maria, _athens, MembershipRole.Student);

        _db.Memberships.Where(m => m.UserId == _maria.Id).ExecuteDelete();
        Assert.Empty(EventsOf(_maria, _athens));

        _db.Users.Where(u => u.Id == _katerina.Id).ExecuteDelete();
        Assert.Empty(EventsOf(_katerina, _athens));

        _db.Notifications.ExecuteDelete();
        _db.OutgoingEmails.ExecuteDelete();
        _db.Organizations.Where(o => o.Id == _patras.Id).ExecuteDelete();
        Assert.Empty(_db.MembershipEvents.Where(e => e.OrganizationId == _patras.Id));
        Assert.Equal(2, EventsOf(_petros, _athens).Count);
    }

    // Step 2's clean-up never takes an account an event points at (none can exist for an account that never signed in;
    // checked anyway, as for the other rows).
    [Fact]
    public async Task TheCleanUp_KeepsAnUnconfirmedAccountAnEventNamesAsWhoDidIt()
    {
        var stranger = new ApplicationUser
        {
            UserName = "stranger@test.example", Email = "stranger@test.example", FirstName = "S", LastName = "T",
            CreatedAt = Now.AddDays(-30),
        };
        _db.Users.Add(stranger);
        _db.SaveChanges();
        Membership katerina = AddRole(_katerina, _athens, MembershipRole.Student);
        _db.MembershipEvents.Add(new MembershipEvent
        {
            OrganizationId = _athens.Id, MembershipId = katerina.Id, UserId = _katerina.Id, Role = MembershipRole.Student,
            Kind = MembershipEventKind.Approved, At = Now, ById = stranger.Id,
        });
        _db.SaveChanges();

        AccountCleanupResult result = await new UnconfirmedAccountCleanup(_db, Options.Create(new AccountCleanupSettings()), _clock,
            NullLogger<UnconfirmedAccountCleanup>.Instance).RunAsync();

        Assert.Equal((0, 1), (result.Removed, result.Kept));
        Assert.True(_db.Users.Any(u => u.Id == stranger.Id));
    }

    // The database itself refuses an event whose school isn't its membership's (the foreign key is on both).
    [Fact]
    public void AnEventNamingAnotherSchoolThanItsMembership_IsRefusedByTheDatabase()
    {
        Membership katerina = AddRole(_katerina, _athens, MembershipRole.Student);
        _db.MembershipEvents.Add(new MembershipEvent
        {
            OrganizationId = _patras.Id, MembershipId = katerina.Id, UserId = _katerina.Id, Role = MembershipRole.Student,
            Kind = MembershipEventKind.Asked, At = Now, ById = _katerina.Id,
        });

        Assert.Throws<DbUpdateException>(() => _db.SaveChanges());
    }

    // ---- What the rows already kept (owner, Q4) ----

    // The migration's backfill, on SQLite, against membership rows of every kind (as the app left them before history
    // was recorded): each becomes the events it can tell, marked FromBefore.
    [Fact]
    public void TheMigrationsBackfill_TurnsWhatTheRowsKeptIntoEvents_MarkedFromBefore()
    {
        DateTime t = new(2026, 10, 1, 9, 0, 0, DateTimeKind.Utc);
        DateTime Day(int n) => t.AddDays(n);
        var volos = AddOrganization("Volos Drama Lab", "VOLOS26", _katerina);
        Membership Row(ApplicationUser user, Organization organization, MembershipRole role, MembershipStatus status, Action<Membership> set)
        {
            var row = new Membership { UserId = user.Id, OrganizationId = organization.Id, Role = role, Status = status, RequestedAt = Day(0) };
            set(row);
            _db.Memberships.Add(row);
            return row;
        }

        // Waiting, never decided.
        Membership waiting = Row(_katerina, _athens, MembershipRole.Student, MembershipStatus.Pending, _ => { });
        // Approved, with who (B6 step 6 on).
        Membership approved = Row(_petros, _athens, MembershipRole.Teacher, MembershipStatus.Active, m => { m.DecidedAt = Day(1); m.DecidedById = _eleni.Id; });
        // Approved before who decided was recorded.
        Membership approvedLongAgo = Row(_maria, _athens, MembershipRole.Student, MembershipStatus.Active, m => m.DecidedAt = Day(1));
        // Turned down, still.
        Membership turnedDown = Row(_maria, _athens, MembershipRole.Teacher, MembershipStatus.Rejected,
            m => { m.DecidedAt = Day(2); m.DecidedById = _anna.Id; m.LastRejectedAt = Day(2); m.RejectionReason = "Full"; });
        // Turned down, then asked again (who turned it down is kept on the row).
        Membership askedAgain = Row(_petros, _athens, MembershipRole.Student, MembershipStatus.Pending,
            m => { m.RequestedAt = Day(3); m.DecidedById = _anna.Id; m.LastRejectedAt = Day(2); m.RejectionReason = "Not yet"; });
        // Turned down, then approved after all: DecidedById is the approver, so the turn-down names nobody.
        Membership approvedAfterAll = Row(_katerina, _patras, MembershipRole.Teacher, MembershipStatus.Active,
            m => { m.DecidedAt = Day(4); m.DecidedById = _nikos.Id; m.LastRejectedAt = Day(2); m.RejectionReason = "Hmm"; });
        // Approved, then removed.
        Membership removed = Row(_katerina, _athens, MembershipRole.Teacher, MembershipStatus.Removed,
            m => { m.DecidedAt = Day(1); m.DecidedById = _eleni.Id; m.RemovedAt = Day(5); m.RemovedById = _anna.Id; });
        // Removed, then asked again (who approved them before is cleared).
        Membership back = Row(_maria, _patras, MembershipRole.Student, MembershipStatus.Pending,
            m => { m.RequestedAt = Day(6); m.RemovedAt = Day(5); m.RemovedById = _nikos.Id; });
        // Removed, asked again, then turned down: still asked again after the removal (the turn-down answered it).
        Membership backThenTurnedDown = Row(_petros, _patras, MembershipRole.Teacher, MembershipStatus.Rejected,
            m => { m.RemovedAt = Day(5); m.RemovedById = _nikos.Id; m.RequestedAt = Day(6); m.DecidedAt = Day(7); m.DecidedById = _nikos.Id; m.LastRejectedAt = Day(7); m.RejectionReason = "No room"; });
        // A school's first admin (the requester, nobody recorded) and an admin made by someone.
        Membership firstAdmin = Row(_katerina, volos, MembershipRole.Admin, MembershipStatus.Active, m => m.DecidedAt = Day(1));
        Membership madeAdmin = Row(_petros, volos, MembershipRole.Admin, MembershipStatus.Active, m => { m.DecidedAt = Day(2); m.DecidedById = _katerina.Id; });
        // A removed admin, made one before who decided was recorded.
        Membership removedAdmin = Row(_maria, volos, MembershipRole.Admin, MembershipStatus.Removed,
            m => { m.DecidedAt = Day(1); m.RemovedAt = Day(3); m.RemovedById = _katerina.Id; });
        _db.SaveChanges();
        _db.MembershipEvents.ExecuteDelete();

        _db.Database.ExecuteSqlRaw(MembershipEventsMigration.BackfillSql);

        var events = _db.MembershipEvents.AsNoTracking().ToList();
        Assert.All(events, e => Assert.True(e.FromBefore));
        Assert.All(events, e => Assert.Null(e.Kind == MembershipEventKind.TurnedDown ? null : e.Reason));
        List<(int, MembershipEventKind, DateTime, string?, string?)> Of(Membership row) =>
            events.Where(e => e.MembershipId == row.Id)
                .Select(e => { Assert.Equal((row.OrganizationId, row.UserId, row.Role), (e.OrganizationId, e.UserId, e.Role)); return (e.MembershipId, e.Kind, e.At, e.ById, e.Reason); })
                .OrderBy(e => e.At).ThenBy(e => e.Kind).ToList();

        Assert.Equal([(waiting.Id, MembershipEventKind.Asked, Day(0), _katerina.Id, null)], Of(waiting));
        Assert.Equal(
            [(approved.Id, MembershipEventKind.Asked, Day(0), _petros.Id, null), (approved.Id, MembershipEventKind.Approved, Day(1), _eleni.Id, null)],
            Of(approved));
        Assert.Equal(
            [(approvedLongAgo.Id, MembershipEventKind.Asked, Day(0), _maria.Id, null), (approvedLongAgo.Id, MembershipEventKind.Approved, Day(1), null, null)],
            Of(approvedLongAgo));
        Assert.Equal(
            [(turnedDown.Id, MembershipEventKind.Asked, Day(0), _maria.Id, null), (turnedDown.Id, MembershipEventKind.TurnedDown, Day(2), _anna.Id, "Full")],
            Of(turnedDown));
        Assert.Equal(
            [(askedAgain.Id, MembershipEventKind.TurnedDown, Day(2), _anna.Id, "Not yet"), (askedAgain.Id, MembershipEventKind.AskedAgainAfterTurnDown, Day(3), _petros.Id, null)],
            Of(askedAgain));
        Assert.Equal(
            [
                (approvedAfterAll.Id, MembershipEventKind.Asked, Day(0), _katerina.Id, null),
                (approvedAfterAll.Id, MembershipEventKind.TurnedDown, Day(2), null, "Hmm"),
                (approvedAfterAll.Id, MembershipEventKind.Approved, Day(4), _nikos.Id, null),
            ],
            Of(approvedAfterAll));
        Assert.Equal(
            [
                (removed.Id, MembershipEventKind.Asked, Day(0), _katerina.Id, null),
                (removed.Id, MembershipEventKind.Approved, Day(1), _eleni.Id, null),
                (removed.Id, MembershipEventKind.Removed, Day(5), _anna.Id, null),
            ],
            Of(removed));
        Assert.Equal(
            [(back.Id, MembershipEventKind.Removed, Day(5), _nikos.Id, null), (back.Id, MembershipEventKind.AskedAgainAfterRemoval, Day(6), _maria.Id, null)],
            Of(back));
        Assert.Equal(
            [
                (backThenTurnedDown.Id, MembershipEventKind.Removed, Day(5), _nikos.Id, null),
                (backThenTurnedDown.Id, MembershipEventKind.AskedAgainAfterRemoval, Day(6), _petros.Id, null),
                (backThenTurnedDown.Id, MembershipEventKind.TurnedDown, Day(7), _nikos.Id, "No room"),
            ],
            Of(backThenTurnedDown));
        Assert.Equal([(firstAdmin.Id, MembershipEventKind.FirstAdmin, Day(1), null, null)], Of(firstAdmin));
        Assert.Equal([(madeAdmin.Id, MembershipEventKind.MadeAdmin, Day(2), _katerina.Id, null)], Of(madeAdmin));
        Assert.Equal(
            [(removedAdmin.Id, MembershipEventKind.MadeAdmin, Day(1), null, null), (removedAdmin.Id, MembershipEventKind.Removed, Day(3), _katerina.Id, null)],
            Of(removedAdmin));
        // The constructor's three admin rows (no DecidedAt; Eleni and Nikos asked for their schools, Anna didn't).
        Assert.Equal(MembershipEventKind.FirstAdmin, Assert.Single(events, e => e.UserId == _eleni.Id).Kind);
        Assert.Equal(MembershipEventKind.MadeAdmin, Assert.Single(events, e => e.UserId == _anna.Id && e.Role == MembershipRole.Admin).Kind);
        Assert.Equal(12 + 3, events.Select(e => e.MembershipId).Distinct().Count());
    }
}
