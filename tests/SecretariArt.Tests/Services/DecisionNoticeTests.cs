using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// Email notifications step 7: a request decided is told to the person who asked, bell and email, once. A request to
// join a school (Katerina at Athens Drama School, decided by Eleni), and a request to register an organisation
// (Sofia's, decided by the platform admin). A turned-down one carries the reason that was typed.
public sealed class DecisionNoticeTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly MembershipService _memberships;
    private readonly OrganizationService _organizations;
    private readonly ApplicationUser _eleni, _katerina, _sofia;
    private readonly int _athens, _patras;

    public DecisionNoticeTests()
    {
        _connection.Open();
        _db = Context();
        _db.Database.EnsureCreated();
        (_memberships, _organizations) = Services(_db);

        _eleni = AddUser("Eleni");
        _katerina = AddUser("Katerina");
        _sofia = AddUser("Sofia");
        _athens = AddOrganization("Athens Drama School", "ATHENS26");
        _patras = AddOrganization("Patras Dance Studio", "PATRAS26");
        AddRole(_eleni, _athens, MembershipRole.Admin, MembershipStatus.Active);
        AddRole(_eleni, _patras, MembershipRole.Admin, MembershipStatus.Active);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private SecretariArtDbContext Context(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).AddInterceptors(interceptors).Options);

    private (MembershipService, OrganizationService) Services(SecretariArtDbContext db)
    {
        NotificationService notifications = TestEmail.Notifications(db, _clock);
        return (new MembershipService(db, _clock, notifications, new BillingService(db, notifications, _clock, TestText.Payments), TestEmail.Settings(), TestText.Account, TestText.Admin),
                new OrganizationService(db, new InviteCodeGenerator(), _clock, notifications, TestEmail.Outbox(db, _clock), TestText.Account, TestText.Admin));
    }

    private ApplicationUser AddUser(string name)
    {
        var user = new ApplicationUser
        {
            EmailConfirmed = true, UserName = $"{name.ToLowerInvariant()}@test.example", Email = $"{name.ToLowerInvariant()}@test.example", FirstName = name, LastName = "Test",
        };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private int AddOrganization(string name, string code)
    {
        var organization = new Organization
        {
            Name = name, City = "Athens", ContactEmail = "office@test.example", Status = OrganizationStatus.Active, InviteCode = code,
            RequestedById = _eleni.Id,
        };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        return organization.Id;
    }

    private int AddRole(ApplicationUser user, int organizationId, MembershipRole role, MembershipStatus status)
    {
        var membership = new Membership { UserId = user.Id, OrganizationId = organizationId, Role = role, Status = status };
        _db.Memberships.Add(membership);
        _db.SaveChanges();
        return membership.Id;
    }

    // Sofia's request for a new organisation, waiting for the platform admin.
    private async Task<int> SofiasRequestAsync()
    {
        Assert.True((await _organizations.RequestAsync(_sofia.Id, new OrganizationRequest(
            "Volos Drama Lab", OrganizationType.DramaSchool, "Volos", "office@volos.example", null))).Succeeded);
        return _db.Organizations.Single(o => o.Name == "Volos Drama Lab").Id;
    }

    private List<OutgoingEmail> Outbox() => _db.OutgoingEmails.AsNoTracking().OrderBy(e => e.Id).ToList();

    private List<Notification> Bells() => _db.Notifications.AsNoTracking().OrderBy(n => n.Id).ToList();

    // ---- Joining a school ----

    [Theory]
    [InlineData(MembershipRole.Student, "a student")]
    [InlineData(MembershipRole.Teacher, "a teacher")]
    public async Task AnApprovedRequest_TellsThePerson_BellAndEmail_Once(MembershipRole role, string named)
    {
        int request = AddRole(_katerina, _athens, role, MembershipStatus.Pending);

        Assert.True((await _memberships.ApproveAsync(_athens, request, _eleni.Id)).Succeeded);

        Notification bell = Assert.Single(Bells());
        Assert.Equal((_katerina.Id, (int?)_athens, NotificationKind.JoinApproved, "/"), (bell.UserId, bell.OrganizationId, bell.Kind, bell.Url));
        Assert.Equal($"Athens Drama School: your request to join as {named} was approved. You're now {named} there.", bell.Text);

        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Equal((_katerina.Id, (int?)_athens, "katerina@test.example", NotificationKind.JoinApproved),
            (email.UserId, email.OrganizationId, email.To, email.Kind));
        Assert.Equal("Athens Drama School: your request to join was approved", email.Subject);
        Assert.Contains($"Hello Katerina,\n\nYour request to join as {named} was approved. You're now {named} there.\n\n", email.Body);
        Assert.Contains($"Your schools and requests are on your Home page:\n{TestEmail.PublicUrl}/\n", email.Body);
        // Approved before the email was made: the footer says why with the new role.
        Assert.Contains($"You get this email because you're {named} at Athens Drama School.", email.Body);
        // Membership emails can't be turned off: the footer only links the settings.
        Assert.DoesNotContain("Turn off", email.Body);
        Assert.DoesNotContain("Patras", email.Body + email.HtmlBody);
        Assert.Equal(email.CreatedAt, email.NextAttemptAt);  // at once
    }

    [Fact]
    public async Task ATurnedDownRequest_TellsThePersonTheReason_EncodedInTheEmail()
    {
        int request = AddRole(_katerina, _athens, MembershipRole.Student, MembershipStatus.Pending);
        const string reason = "Our <b>spring</b> classes are full & \"waiting\" lists closed.\nTry again in May.";

        Assert.True((await _memberships.RejectAsync(_athens, request, "  " + reason + " ", _eleni.Id)).Succeeded);

        Notification bell = Assert.Single(Bells());
        Assert.Equal((_katerina.Id, (int?)_athens, NotificationKind.JoinTurnedDown, "/"), (bell.UserId, bell.OrganizationId, bell.Kind, bell.Url));
        Assert.Equal($"Athens Drama School: your request to join as a student was turned down. The reason given: “{reason}”", bell.Text);

        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Equal((_katerina.Id, (int?)_athens, NotificationKind.JoinTurnedDown), (email.UserId, email.OrganizationId, email.Kind));
        Assert.Equal("Athens Drama School: your request to join was turned down", email.Subject);
        Assert.Contains($"Your request to join as a student was turned down. The reason given: “{reason}”", email.Body);
        Assert.Contains($"Your schools and requests are on your Home page:\n{TestEmail.PublicUrl}/\n", email.Body);
        Assert.Contains("You get this email because you asked to join Athens Drama School.", email.Body);
        // The admin's words are text in the HTML part, never markup.
        Assert.Contains("Our &lt;b&gt;spring&lt;/b&gt; classes are full &amp; &quot;waiting&quot; lists closed.", email.HtmlBody);
        Assert.DoesNotContain("<b>spring", email.HtmlBody);
        // And the stored decision is the trimmed reason, as before.
        Assert.Equal(reason, _db.Memberships.AsNoTracking().Single(m => m.Id == request).RejectionReason);
    }

    [Fact]
    public async Task AVeryLongReason_IsCutOnTheBell_ButTheRequestKeepsIt()
    {
        int request = AddRole(_katerina, _athens, MembershipRole.Student, MembershipStatus.Pending);
        string reason = new('x', RejectionReasons.MaxLength);

        Assert.True((await _memberships.RejectAsync(_athens, request, reason, _eleni.Id)).Succeeded);

        // Cut inside the quote, which still closes (QA L10).
        string bell = Assert.Single(Bells()).Text;
        Assert.True(bell.Length <= TextLimits.Long);
        Assert.EndsWith("…”", bell);
        Assert.Equal(reason, _db.Memberships.AsNoTracking().Single(m => m.Id == request).RejectionReason);
        Assert.Single(Outbox());
    }

    [Fact]
    public async Task ARejectionUndoneByApproving_TellsThemTheyreIn()
    {
        int request = AddRole(_katerina, _athens, MembershipRole.Student, MembershipStatus.Pending);
        Assert.True((await _memberships.RejectAsync(_athens, request, "Full", _eleni.Id)).Succeeded);

        Assert.True((await _memberships.ApproveAsync(_athens, request, _eleni.Id)).Succeeded);

        Assert.Equal([NotificationKind.JoinTurnedDown, NotificationKind.JoinApproved], Outbox().Select(e => e.Kind));
        Assert.Equal([NotificationKind.JoinTurnedDown, NotificationKind.JoinApproved], Bells().Select(n => n.Kind));
    }

    [Fact]
    public async Task ARefusedDecision_TellsNobody()
    {
        int request = AddRole(_katerina, _athens, MembershipRole.Student, MembershipStatus.Pending);
        int removed = AddRole(_sofia, _athens, MembershipRole.Student, MembershipStatus.Removed);

        Assert.False((await _memberships.RejectAsync(_athens, request, "  ", _eleni.Id)).Succeeded);
        Assert.False((await _memberships.ApproveAsync(_athens, removed, _eleni.Id)).Succeeded);
        // Another school's request, by its id: not found here.
        int patrasRequest = AddRole(_katerina, _patras, MembershipRole.Student, MembershipStatus.Pending);
        Assert.False((await _memberships.ApproveAsync(_athens, patrasRequest, _eleni.Id)).Succeeded);

        Assert.Empty(Bells());
        Assert.Empty(Outbox());
    }

    // Two admins approve (or turn down) the same request at once: the other's decision is saved just before this one
    // starts its transaction. One decision, one notice; the second is told it's already handled.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoAdminsDecidingAtOnce_TellThePersonOnce(bool approve)
    {
        int request = AddRole(_katerina, _athens, MembershipRole.Student, MembershipStatus.Pending);
        ApplicationUser other = AddUser("Petros");
        await using SecretariArtDbContext first = Context();
        await using SecretariArtDbContext second = Context(new RaceBeforeTransaction(async () =>
        {
            var (theFirst, _) = Services(first);
            ServiceResult done = approve
                ? await theFirst.ApproveAsync(_athens, request, other.Id)
                : await theFirst.RejectAsync(_athens, request, "Full", other.Id);
            Assert.True(done.Succeeded);
        }));
        var (theSecond, _) = Services(second);

        ServiceResult late = approve
            ? await theSecond.ApproveAsync(_athens, request, _eleni.Id)
            : await theSecond.RejectAsync(_athens, request, "Also full", _eleni.Id);

        Assert.Equal((false, "This request has already been handled."), (late.Succeeded, late.Error));
        Assert.Single(Bells());
        Assert.Single(Outbox());
        Membership stored = _db.Memberships.AsNoTracking().Single(m => m.Id == request);
        Assert.Equal(other.Id, stored.DecidedById);
    }

    // An approve racing a reject: the approve was meant for the waiting request the admin saw. The reject is saved just
    // before the approve claims it, so the approve is told it's already handled, and only the turned-down notice goes.
    [Fact]
    public async Task AnApproveRacingAReject_IsAlreadyHandled()
    {
        int request = AddRole(_katerina, _athens, MembershipRole.Student, MembershipStatus.Pending);
        ApplicationUser other = AddUser("Petros");
        await using SecretariArtDbContext first = Context();
        await using SecretariArtDbContext second = Context(new RaceBeforeTransaction(async () =>
        {
            var (theFirst, _) = Services(first);
            Assert.True((await theFirst.RejectAsync(_athens, request, "Full", other.Id)).Succeeded);
        }));
        var (theSecond, _) = Services(second);

        ServiceResult late = await theSecond.ApproveAsync(_athens, request, _eleni.Id);

        Assert.Equal((false, "This request has already been handled."), (late.Succeeded, late.Error));
        Assert.Equal(MembershipStatus.Rejected, _db.Memberships.AsNoTracking().Single(m => m.Id == request).Status);
        Assert.Equal([NotificationKind.JoinTurnedDown], Outbox().Select(e => e.Kind));

        // Approving it after all, deliberately (from a page showing it turned down), still works.
        await using SecretariArtDbContext later = Context();
        var (fresh, _) = Services(later);
        Assert.True((await fresh.ApproveAsync(_athens, request, _eleni.Id)).Succeeded);
        Assert.Equal([NotificationKind.JoinTurnedDown, NotificationKind.JoinApproved], Outbox().Select(e => e.Kind));
    }

    // Security review: an admin turning the same address down again and again (a stranger's address registered by
    // someone else, asking again every ten minutes) sends it the admin's words each time. The turned-down emails count
    // towards the daily limit like any other: the 21st of the day is replaced by the "more under the bell" email and
    // the rest are held back. An approval still goes past the limit.
    [Fact]
    public async Task TurnedDownEmails_AreHeldBackByTheDailyLimit_ButAnApprovalIsNot()
    {
        int request = AddRole(_katerina, _athens, MembershipRole.Student, MembershipStatus.Pending);
        for (int i = 0; i < EmailDigest.DailyLimit + 2; i++)
        {
            Assert.True((await _memberships.RejectAsync(_athens, request, $"Spam {i}", _eleni.Id)).Succeeded);
            _db.Memberships.Where(m => m.Id == request).ExecuteUpdate(set => set.SetProperty(m => m.Status, MembershipStatus.Pending));
            _clock.Advance(TimeSpan.FromMinutes(1));
        }
        Assert.True((await _memberships.ApproveAsync(_athens, request, _eleni.Id)).Succeeded);
        var sender = TestEmail.Sender();

        OutboxRun run = await TestEmail.Worker(_db, _clock, sender).SendDueAsync();

        Assert.Equal(new OutboxRun(EmailDigest.DailyLimit + 2, 0, 0, Capped: 1), run);
        List<OutgoingEmail> rows = Outbox();
        Assert.Equal(OutgoingEmailStatus.Capped, rows[EmailDigest.DailyLimit + 1].Status);
        Assert.Equal(EmailDigest.DailyLimit, sender.All.Count(m => m.Subject == "Athens Drama School: your request to join was turned down"));
        Assert.Contains(sender.All, m => m.Subject == "Athens Drama School: your request to join was approved");
    }

    // ---- Registering an organisation ----

    [Fact]
    public async Task AnApprovedOrganisation_TellsTheRequester_NowItsAdmin()
    {
        int volos = await SofiasRequestAsync();

        Assert.True((await _organizations.ApproveAsync(volos)).Succeeded);

        Notification bell = Assert.Single(Bells());
        Assert.Equal((_sofia.Id, (int?)volos, NotificationKind.OrganizationApproved, "/"), (bell.UserId, bell.OrganizationId, bell.Kind, bell.Url));
        Assert.StartsWith("Volos Drama Lab: your organisation was approved, and you're its admin. To invite your teachers and students, share its invite code from Members.", bell.Text);

        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Equal((_sofia.Id, (int?)volos, "sofia@test.example"), (email.UserId, email.OrganizationId, email.To));
        Assert.Equal("Volos Drama Lab: your organisation was approved", email.Subject);
        Assert.Contains("Your organisation was approved, and you're its admin. To invite your teachers and students, share its invite code from Members.", email.Body);
        Assert.Contains($"Your schools and requests are on your Home page:\n{TestEmail.PublicUrl}/\n", email.Body);
        Assert.Contains("You get this email because you're an admin at Volos Drama Lab.", email.Body);
        Assert.DoesNotContain("Athens", email.Body);
        Organization stored = _db.Organizations.AsNoTracking().Single(o => o.Id == volos);
        Assert.Equal((OrganizationStatus.Active, true), (stored.Status, stored.InviteCode != null));
    }

    // Turned down, the organisation never becomes a school, but its row stays (Rejected): the notice and the email
    // belong to it, so the email names one organisation and the outbox counts it like any other.
    [Fact]
    public async Task ATurnedDownOrganisation_TellsTheRequesterTheReason()
    {
        int volos = await SofiasRequestAsync();
        const string reason = "Please use your school's <i>official</i> name.";

        Assert.True((await _organizations.RejectAsync(volos, reason)).Succeeded);

        Notification bell = Assert.Single(Bells());
        Assert.Equal((_sofia.Id, (int?)volos, NotificationKind.OrganizationTurnedDown), (bell.UserId, bell.OrganizationId, bell.Kind));
        Assert.Equal($"Volos Drama Lab: your request to register this organisation was turned down. The reason given: “{reason}”", bell.Text);

        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Equal((_sofia.Id, (int?)volos, NotificationKind.OrganizationTurnedDown), (email.UserId, email.OrganizationId, email.Kind));
        Assert.Equal("Volos Drama Lab: your organisation request was turned down", email.Subject);
        Assert.Contains($"Your request to register this organisation was turned down. The reason given: “{reason}”", email.Body);
        Assert.Contains("You get this email because you asked to register Volos Drama Lab on SecretariArt.", email.Body);
        Assert.Contains("&lt;i&gt;official&lt;/i&gt;", email.HtmlBody);
        Assert.DoesNotContain("<i>official", email.HtmlBody);
        Organization stored = _db.Organizations.AsNoTracking().Single(o => o.Id == volos);
        Assert.Equal((OrganizationStatus.Rejected, reason, (string?)null), (stored.Status, stored.RejectionReason, stored.InviteCode));
    }

    [Fact]
    public async Task AnOrganisationDecidedTwice_IsToldOnce()
    {
        int volos = await SofiasRequestAsync();
        Assert.True((await _organizations.RejectAsync(volos, "Duplicate")).Succeeded);

        Assert.False((await _organizations.ApproveAsync(volos)).Succeeded);
        Assert.False((await _organizations.RejectAsync(volos, "Again")).Succeeded);

        Assert.Single(Bells());
        Assert.Single(Outbox());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoPlatformAdminsDecidingAtOnce_TellTheRequesterOnce(bool approve)
    {
        int volos = await SofiasRequestAsync();
        await using SecretariArtDbContext first = Context();
        await using SecretariArtDbContext second = Context(new RaceBeforeTransaction(async () =>
        {
            var (_, theFirst) = Services(first);
            Assert.True((approve ? await theFirst.ApproveAsync(volos) : await theFirst.RejectAsync(volos, "Duplicate")).Succeeded);
        }));
        var (_, theSecond) = Services(second);

        ServiceResult late = approve ? await theSecond.ApproveAsync(volos) : await theSecond.RejectAsync(volos, "Duplicate");

        Assert.Equal((false, "This request has already been handled."), (late.Succeeded, late.Error));
        Assert.Single(Bells());
        Assert.Single(Outbox());
        Assert.Equal(approve ? 1 : 0, _db.Memberships.Count(m => m.OrganizationId == volos));
    }
}
