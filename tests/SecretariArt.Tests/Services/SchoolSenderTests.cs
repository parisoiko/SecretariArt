using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.Tests.Integration;

namespace SecretariArt.Tests.Services;

// Email notifications step 8 (owner, Q4 A): a school's emails come from "{School} via SecretariArt" at the one
// SecretariArt address, replies go to the office email its admins set (Reply-To), and without one the footer says
// replies aren't read. Account emails and the platform's own decisions stay "SecretariArt", with no Reply-To.
// Athens has an office email; Patras hasn't. Dimitra is at both; Giorgos at Athens.
public sealed class SchoolSenderTests : IDisposable
{
    private const string Office = "office@athensdrama.test";
    private static readonly MailboxAddress From = MailboxAddress.Parse("SecretariArt <no-reply@secretariart.test>");

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly NotificationService _notifications;
    private readonly OrganizationService _organizations;
    private readonly CapturedEmails _sent = new();
    private readonly int _athens, _patras;
    private readonly ApplicationUser _eleni, _dimitra, _giorgos;

    public SchoolSenderTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
        _notifications = TestEmail.Notifications(_db, _clock);
        _organizations = new OrganizationService(_db, new InviteCodeGenerator(), _clock, _notifications, TestEmail.Outbox(_db, _clock), TestText.Account, TestText.Admin);

        _eleni = AddUser("Eleni");
        _dimitra = AddUser("Dimitra");
        _giorgos = AddUser("Giorgos");
        _athens = AddOrganization("Athens Drama School", Office);
        _patras = AddOrganization("Patras Dance Studio", null);
        AddRole(_eleni, _athens, MembershipRole.Admin);
        AddRole(_dimitra, _athens, MembershipRole.Teacher);
        AddRole(_dimitra, _patras, MembershipRole.Student);
        AddRole(_giorgos, _athens, MembershipRole.Student);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private ApplicationUser AddUser(string name)
    {
        string email = $"{name.ToLowerInvariant()}@test.example";
        var user = new ApplicationUser { EmailConfirmed = true, UserName = email, Email = email, FirstName = name, LastName = "Test" };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private int AddOrganization(string name, string? office)
    {
        var organization = new Organization
        {
            Name = name, City = "City", ContactEmail = "requester@test.example", OfficeEmail = office, Status = OrganizationStatus.Active,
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

    private async Task NotifyAsync(ApplicationUser person, int organizationId, NotificationKind kind, string text)
    {
        await _notifications.AddAsync([person.Id], organizationId, kind, Wording.Same(text), "/schedule");
        await _db.SaveChangesAsync();
    }

    private EmailOutboxSender Worker() => TestEmail.Worker(_db, _clock, _sent);

    private static MimeMessage RoundTrip(EmailMessage email)
    {
        using var stream = new MemoryStream();
        EmailMime.Build(email, From, DateTimeOffset.UtcNow).WriteTo(stream);
        stream.Position = 0;
        return MimeMessage.Load(stream);
    }

    // ---- The sender's name ----

    [Fact]
    public void ASchoolsSender_IsItsNameViaSecretariArt()
    {
        Assert.Equal("Athens Drama School via SecretariArt", EmailMime.SchoolSender("Athens Drama School"));
        Assert.Equal("Δραματική Σχολή Αθηνών via SecretariArt", EmailMime.SchoolSender("Δραματική Σχολή Αθηνών"));
    }

    // A name with line breaks, quotes and angle brackets ends up as one display name on one header line, at the
    // configured address: no Bcc, no second From, no address taken from the name.
    [Theory]
    [InlineData("Atelier\r\nBcc: everyone@example.com", "Atelier Bcc: everyone@example.com via SecretariArt")]
    [InlineData("Atelier{LS}{PS}	Two", "Atelier Two via SecretariArt")]
    [InlineData("\"Atelier\" <evil@example.com>", "\"Atelier\" <evil@example.com> via SecretariArt")]
    [InlineData("Atelier\\\", Bcc: x@example.com", "Atelier\\\", Bcc: x@example.com via SecretariArt")]
    public void AHostileSchoolName_IsOneCleanDisplayName(string school, string expected)
    {
        // The Unicode line and paragraph separators, written as tokens: in the source they would end the line.
        school = school.Replace("{LS}", ((char)0x2028).ToString()).Replace("{PS}", ((char)0x2029).ToString());
        string sender = EmailMime.SchoolSender(school);
        Assert.Equal(expected, sender);

        MimeMessage read = RoundTrip(new EmailMessage("maria@test.example", "Hello", "Body") { FromName = sender });

        MailboxAddress from = Assert.Single(read.From.Mailboxes);
        Assert.Equal(expected, from.Name);
        Assert.Equal("no-reply@secretariart.test", from.Address);
        Assert.Empty(read.Bcc);
        Assert.Empty(read.Cc);
        Assert.Single(read.To.Mailboxes);
        Assert.Empty(read.ReplyTo);
    }

    // A long name is cut at a word, with "…", so "via SecretariArt" still shows in an inbox's sender column.
    [Fact]
    public void AVeryLongSchoolName_IsCutAtAWord()
    {
        string sender = EmailMime.SchoolSender("The Very Long Named Academy of Dramatic Arts, Music and Contemporary Dance of Northern Greece");

        Assert.Equal("The Very Long Named Academy of Dramatic… via SecretariArt", sender);
        Assert.True(sender.Length <= EmailMime.SchoolSenderMaxLength + " via SecretariArt".Length);
        // One long word: cut inside it.
        Assert.Equal(new string('A', EmailMime.SchoolSenderMaxLength - 1) + "… via SecretariArt", EmailMime.SchoolSender(new string('A', 200)));
    }

    // ---- A school's emails ----

    [Fact]
    public async Task ASchoolWithAnOfficeEmail_SendsAsItself_AndRepliesGoToItsOffice()
    {
        await NotifyAsync(_giorgos, _athens, NotificationKind.PaymentReceived, "Athens Drama School: payment of €35.00 received.");
        await Worker().SendDueAsync();

        EmailMessage email = Assert.Single(_sent.All);
        Assert.Equal("Athens Drama School via SecretariArt", email.FromName);
        Assert.Equal(Office, email.ReplyTo);
        Assert.Contains($"Sent by SecretariArt for Athens Drama School.\nReplies to this email go to the office at {Office}.\n", email.Body);
        Assert.Contains($"Replies to this email go to the office at {Office}.", email.HtmlBody);

        MimeMessage read = RoundTrip(email);
        Assert.Equal(Office, Assert.Single(read.ReplyTo.Mailboxes).Address);
        Assert.Equal(("Athens Drama School via SecretariArt", "no-reply@secretariart.test"),
            (read.From.Mailboxes.Single().Name, read.From.Mailboxes.Single().Address));
    }

    // Dimitra's Athens email replies to Athens' office; her Patras one has no Reply-To at all (Patras set none), and
    // says replies aren't read. Neither names the other school's office.
    [Fact]
    public async Task OneSchoolsReplyTo_IsNeverOnAnotherSchoolsEmail()
    {
        await NotifyAsync(_dimitra, _athens, NotificationKind.PaymentReceived, "Athens Drama School: payment received.");
        await NotifyAsync(_dimitra, _patras, NotificationKind.PaymentReceived, "Patras Dance Studio: payment received.");
        await Worker().SendDueAsync();

        List<EmailMessage> hers = _sent.To(_dimitra.Email!);
        EmailMessage athens = Assert.Single(hers, e => e.Subject.StartsWith("Athens", StringComparison.Ordinal));
        EmailMessage patras = Assert.Single(hers, e => e.Subject.StartsWith("Patras", StringComparison.Ordinal));
        Assert.Equal((Office, "Athens Drama School via SecretariArt"), (athens.ReplyTo, athens.FromName));
        Assert.Equal(((string?)null, "Patras Dance Studio via SecretariArt"), (patras.ReplyTo, patras.FromName));
        Assert.Contains("Replies to this email aren't read: please contact Patras Dance Studio directly.\n", patras.Body);
        Assert.Contains("Replies to this email aren&#x27;t read: please contact Patras Dance Studio directly.", patras.HtmlBody);
        Assert.DoesNotContain(Office, patras.Body + patras.HtmlBody);
        Assert.Empty(RoundTrip(patras).ReplyTo);
    }

    // Grouped class changes (step 6) and the "more news under the bell" email the worker writes itself keep the
    // school's sender, Reply-To and footer.
    [Fact]
    public async Task GroupedAndLimitEmails_KeepTheSchoolsSenderAndReplyTo()
    {
        await NotifyAsync(_giorgos, _athens, NotificationKind.ClassChanged, "Athens Drama School: Acting I (group A) moved to Thursday.");
        await NotifyAsync(_giorgos, _athens, NotificationKind.ClassChanged, "Athens Drama School: Acting I (group A) moved to Friday.");
        _clock.Advance(TimeSpan.FromMinutes(11));
        await Worker().SendDueAsync();

        EmailMessage grouped = Assert.Single(_sent.All);
        Assert.Equal("Athens Drama School: 2 changes to your classes", grouped.Subject);
        Assert.Equal(("Athens Drama School via SecretariArt", Office), (grouped.FromName, grouped.ReplyTo));
        Assert.Contains($"Replies to this email go to the office at {Office}.", grouped.Body);

        _sent.Clear();
        for (int i = 1; i <= EmailDigest.DailyLimit; i++)
        {
            await _notifications.AddAsync([_giorgos.Id], _athens, NotificationKind.PaymentReceived, Wording.Same($"Athens Drama School: payment {i} received."), "/payments");
        }
        await _db.SaveChangesAsync();
        await Worker().SendDueAsync();

        EmailMessage overflow = _sent.All[^1];
        Assert.Equal("Athens Drama School: more news under the bell", overflow.Subject);
        Assert.Equal(("Athens Drama School via SecretariArt", Office), (overflow.FromName, overflow.ReplyTo));
        Assert.Contains($"Replies to this email go to the office at {Office}.", overflow.Body);
    }

    // RemovalNotice writes its own email (B6): it comes from the school too.
    [Fact]
    public async Task ARemovalEmail_InItsOwnWords_AlsoComesFromTheSchool()
    {
        var memberships = new MembershipService(_db, _clock, _notifications, new BillingService(_db, _notifications, _clock, TestText.Payments), TestEmail.Settings(), TestText.Account, TestText.Admin);
        Assert.True((await memberships.RemoveAsync(_athens, _giorgos.Id, [MembershipRole.Student], _eleni.Id)).Succeeded);
        await Worker().SendDueAsync();

        EmailMessage email = Assert.Single(_sent.To(_giorgos.Email!));
        Assert.Equal("You're no longer a student at Athens Drama School", email.Subject);
        Assert.Equal(("Athens Drama School via SecretariArt", Office), (email.FromName, email.ReplyTo));
    }

    // ---- Emails that aren't a school's ----

    // The platform decided: "SecretariArt", no Reply-To and no reply line, even when the school has an office email.
    [Theory]
    [InlineData(NotificationKind.OrganizationApproved)]
    [InlineData(NotificationKind.OrganizationTurnedDown)]
    public async Task ThePlatformsOwnDecisions_ComeFromSecretariArt(NotificationKind kind)
    {
        await NotifyAsync(_eleni, _athens, kind, "Athens Drama School: decided.");
        await Worker().SendDueAsync();

        EmailMessage email = Assert.Single(_sent.All);
        Assert.Null(email.FromName);
        Assert.Null(email.ReplyTo);
        Assert.DoesNotContain("Replies to this email", email.Body);
        Assert.Equal("SecretariArt", RoundTrip(email).From.Mailboxes.Single().Name);
        // QA E2: the footer names no school either (a turned-down one never existed on the site).
        Assert.Contains("\nSent by SecretariArt.\n", email.Body);
        Assert.DoesNotContain("Sent by SecretariArt for", email.Body);
        Assert.DoesNotContain("Sent by SecretariArt for", email.HtmlBody);
    }

    // A password reset (an account email) is as before: the configured sender, no Reply-To, no reply line.
    [Fact]
    public async Task AnAccountEmail_IsUnchanged()
    {
        EmailMessage email = await TestEmail.Renderer().RenderAsync("giorgos@test.example",
            PasswordResetService.ResetEmail("Giorgos", "https://secretariart.test/account/reset?code=x"));

        Assert.Null(email.FromName);
        Assert.Null(email.ReplyTo);
        Assert.DoesNotContain("Replies to this email", email.Body + email.HtmlBody);
        MimeMessage read = RoundTrip(email);
        Assert.Equal("SecretariArt", read.From.Mailboxes.Single().Name);
        Assert.Empty(read.ReplyTo);
    }

    // ---- Saving the office email ----

    [Fact]
    public async Task TheOfficeEmail_IsSavedTrimmed_AndEmptyClearsIt()
    {
        ServiceResult saved = await _organizations.SaveOfficeEmailAsync(_patras, "  office@patrasdance.test ", _eleni.Id);

        Assert.True(saved.Succeeded);
        Assert.Equal("office@patrasdance.test", Stored(_patras));
        Assert.Equal(Office, Stored(_athens));

        Assert.True((await _organizations.SaveOfficeEmailAsync(_patras, "   ", _eleni.Id)).Succeeded);
        Assert.Null(Stored(_patras));
    }

    // Not one plain address: refused under the field, and nothing changes.
    [Theory]
    [InlineData("office")]
    [InlineData("office@athensdrama.test, x@example.com")]
    [InlineData("office@athensdrama.test\r\nBcc: x@example.com")]
    [InlineData("Office <office@athensdrama.test>")]
    [InlineData("office@")]
    public async Task AnOfficeEmailThatIsntOneAddress_IsRefusedUnderTheField(string typed)
    {
        ServiceResult refused = await _organizations.SaveOfficeEmailAsync(_athens, typed, _eleni.Id);

        Assert.False(refused.Succeeded);
        Assert.Equal(("Enter one email address, e.g. office@example.com.", nameof(Organization.OfficeEmail)), (refused.Error, refused.Field));
        Assert.Equal(Office, Stored(_athens));
    }

    [Fact]
    public async Task ATooLongOfficeEmail_IsRefused()
    {
        ServiceResult refused = await _organizations.SaveOfficeEmailAsync(_athens, new string('a', 250) + "@x.test", _eleni.Id);

        Assert.False(refused.Succeeded);
        Assert.Equal(nameof(Organization.OfficeEmail), refused.Field);
        Assert.Equal(Office, Stored(_athens));
    }

    private string? Stored(int organizationId) =>
        _db.Organizations.AsNoTracking().Single(o => o.Id == organizationId).OfficeEmail;

    // ---- Names that could pass for the platform (the platform admin's approval page) ----

    [Theory]
    [InlineData("SecretariArt Security Team - verify at secretariart-login.com", "a web address and the word SecretariArt")]
    [InlineData("Athens Drama (www.athens-drama.gr)", "a web address")]
    [InlineData("Visit https://example.com", "a web address")]
    [InlineData("Dance Studio athensdance.gr", "a web address")]
    [InlineData("Write to support@example.com", "an email address")]
    [InlineData("Secretari Art Support", "the word SecretariArt")]
    [InlineData("SECRETARIART", "the word SecretariArt")]
    public void ANameWithAnAddressOrThePlatformsName_IsFlagged(string name, string contains)
    {
        string? warning = OrganizationNameCheck.Warning(name);

        Assert.NotNull(warning);
        Assert.Contains($"it contains {contains}.", warning);
    }

    [Theory]
    [InlineData("Athens Drama School")]
    [InlineData("St. Mary's Conservatoire")]
    [InlineData("Δραματική Σχολή Αθηνών")]
    [InlineData("Arts & Crafts Atelier, Patras")]
    [InlineData("Studio 4.5")]
    [InlineData("Dance & Co.")]
    public void AnOrdinaryName_IsNotFlagged(string name) => Assert.Null(OrganizationNameCheck.Warning(name));

    // ---- Step 8 review ----

    // Invisible format characters are taken out of every header value: a right-to-left override can't turn the
    // sender around, and a zero-width space disappears.
    [Fact]
    public void InvisibleCharacters_AreTakenOutOfTheSender()
    {
        string rlo = ((char)0x202E).ToString(), zwsp = ((char)0x200B).ToString();

        string sender = EmailMime.SchoolSender("School" + rlo);
        Assert.Equal("School via SecretariArt", sender);
        Assert.EndsWith("via SecretariArt", EmailMime.SchoolSender("Athens" + zwsp + " Drama" + rlo + "trA iratercreS"));
        // Ordinal: a culture-aware search ignores format characters and would always "find" one.
        Assert.DoesNotContain((char)0x202E, EmailMime.SchoolSender("Athens" + zwsp + " Drama" + rlo + "trA iratercreS"));
        Assert.Equal("Athens Drama", EmailMime.HeaderValue("Athens" + zwsp + " Drama" + rlo));
    }

    // A long name is never cut between the two halves of an emoji (an unpaired half isn't text).
    [Fact]
    public void TheSenderCut_NeverSplitsACharacter()
    {
        string name = new string('A', EmailMime.SchoolSenderMaxLength - 2) + char.ConvertFromUtf32(0x1F3AD) + "BBBB";

        string sender = EmailMime.SchoolSender(name);

        Assert.Equal(new string('A', EmailMime.SchoolSenderMaxLength - 2) + "… via SecretariArt", sender);
        Assert.DoesNotContain(sender, char.IsSurrogate);
    }

    [Fact]
    public void ANameWithAZeroWidthSpaceInSecretariArt_IsFlagged() =>
        Assert.Contains("the word SecretariArt", OrganizationNameCheck.Warning("Secretari" + (char)0x200B + "Art Academy"));

    // The request form refuses invisible characters in the name, under the field.
    [Theory]
    [InlineData(0x200B)]
    [InlineData(0x202E)]
    [InlineData(0x2028)]
    public async Task ARequestedNameWithInvisibleCharacters_IsRefused(int character)
    {
        ServiceResult refused = await _organizations.RequestAsync(_giorgos.Id,
            new OrganizationRequest("Volos" + (char)character + " Studio", OrganizationType.DanceSchool, "Volos", "owner@test.example", null));

        Assert.False(refused.Succeeded);
        Assert.Equal(("The name has invisible characters in it. Type it again rather than pasting it.", nameof(OrganizationRequest.Name)), (refused.Error, refused.Field));
        Assert.False(_db.Organizations.Any(o => o.City == "Volos"));
    }

    // The office email changed between two grouped class changes: the email's footer (the newest change's) and its
    // Reply-To name the same, new, address.
    [Fact]
    public async Task AGroupedEmail_FooterAndReplyToAgree_WhenTheOfficeChangedMeanwhile()
    {
        await NotifyAsync(_giorgos, _athens, NotificationKind.ClassChanged, "Athens Drama School: Acting I (group A) moved to Thursday.");
        Assert.True((await _organizations.SaveOfficeEmailAsync(_athens, "front-desk@athensdrama.test", _eleni.Id)).Succeeded);
        await NotifyAsync(_giorgos, _athens, NotificationKind.ClassChanged, "Athens Drama School: Acting I (group A) moved to Friday.");
        _clock.Advance(TimeSpan.FromMinutes(11));
        await Worker().SendDueAsync();

        EmailMessage grouped = Assert.Single(_sent.To(_giorgos.Email!));
        Assert.Equal("Athens Drama School: 2 changes to your classes", grouped.Subject);
        Assert.Equal("front-desk@athensdrama.test", grouped.ReplyTo);
        Assert.Contains("Replies to this email go to the office at front-desk@athensdrama.test.", grouped.Body);
        Assert.DoesNotContain(Office, grouped.Body + grouped.HtmlBody);
    }

    // A change is announced: the school's other admins (bell and email, never the one who changed it), and the old
    // address, from the school with no Reply-To and without the new address.
    [Fact]
    public async Task ChangingTheOfficeEmail_TellsTheOtherAdmins_AndTheOldAddress()
    {
        AddRole(_dimitra, _athens, MembershipRole.Admin);

        Assert.True((await _organizations.SaveOfficeEmailAsync(_athens, "front-desk@athensdrama.test", _eleni.Id)).Succeeded);
        await Worker().SendDueAsync();

        Notification bell = Assert.Single(_db.Notifications.AsNoTracking().ToList());
        Assert.Equal((_dimitra.Id, NotificationKind.OfficeEmailChanged, $"/admin/{_athens}/settings"), (bell.UserId, bell.Kind, bell.Url));
        Assert.Equal($"Athens Drama School: Eleni Test changed the office email from {Office} to front-desk@athensdrama.test.", bell.Text);
        Assert.Empty(_sent.To(_eleni.Email!));

        EmailMessage toDimitra = Assert.Single(_sent.To(_dimitra.Email!));
        Assert.Equal("Athens Drama School: the office email changed", toDimitra.Subject);
        Assert.Contains("Eleni Test changed the office email from", toDimitra.Body);
        // No Reply-To: never the new address it warns about. The footer points to Settings instead.
        Assert.Null(toDimitra.ReplyTo);
        Assert.Equal("Athens Drama School via SecretariArt", toDimitra.FromName);
        Assert.Contains("Replies to this email aren't read: check the office email on Athens Drama School's Settings page.\n", toDimitra.Body);
        Assert.DoesNotContain("go to the office at", toDimitra.Body);
        Assert.Empty(RoundTrip(toDimitra).ReplyTo);

        EmailMessage toOld = Assert.Single(_sent.To(Office));
        Assert.Equal("Athens Drama School: this address is no longer its office email", toOld.Subject);
        Assert.Equal(("Athens Drama School via SecretariArt", (string?)null), (toOld.FromName, toOld.ReplyTo));
        Assert.Contains($"so replies to the school's emails won't come to {Office} any more.", toOld.Body);
        Assert.Contains("Replies to this email aren't read: please contact Athens Drama School directly.", toOld.Body);
        Assert.DoesNotContain("front-desk", toOld.Body + toOld.HtmlBody);
        Assert.DoesNotContain("Eleni", toOld.Body + toOld.HtmlBody);
        Assert.Empty(RoundTrip(toOld).ReplyTo);
    }

    // Set from none: the other admins hear of it, no old address to tell. Removed: they hear that replies aren't
    // read now. The same address again: nothing.
    [Fact]
    public async Task SettingAndRemovingTheOfficeEmail_AreAnnounced_TheSameAddressIsNot()
    {
        AddRole(_eleni, _patras, MembershipRole.Admin);
        AddRole(_giorgos, _patras, MembershipRole.Admin);

        Assert.True((await _organizations.SaveOfficeEmailAsync(_patras, "office@patras.test", _eleni.Id)).Succeeded);
        Assert.True((await _organizations.SaveOfficeEmailAsync(_patras, "OFFICE@patras.test", _eleni.Id)).Succeeded);
        Assert.True((await _organizations.SaveOfficeEmailAsync(_patras, "", _eleni.Id)).Succeeded);
        await Worker().SendDueAsync();

        Assert.Equal(
        [
            "Patras Dance Studio: Eleni Test set the office email to office@patras.test.",
            "Patras Dance Studio: Eleni Test removed the office email (OFFICE@patras.test): replies to the school's emails aren't read now.",
        ], _db.Notifications.AsNoTracking().Where(n => n.UserId == _giorgos.Id).OrderBy(n => n.Id).Select(n => n.Text).ToList());
        Assert.Equal(2, _sent.To(_giorgos.Email!).Count);
        Assert.Single(_sent.To("OFFICE@patras.test"));
        Assert.Empty(_sent.To("office@patras.test"));
    }

    // Flipping the office email back and forth: the other admin gets every bell but at most three emails that day, and
    // each old address at most three; the next day they're emailed again.
    [Fact]
    public async Task OfficeEmailChangeEmails_AreCappedPerAddressADay()
    {
        AddRole(_dimitra, _athens, MembershipRole.Admin);
        const string other = "front-desk@athensdrama.test";

        for (int i = 0; i < 7; i++)
        {
            Assert.True((await _organizations.SaveOfficeEmailAsync(_athens, i % 2 == 0 ? other : Office, _eleni.Id)).Succeeded);
        }
        await Worker().SendDueAsync();

        Assert.Equal(7, _db.Notifications.Count(n => n.UserId == _dimitra.Id && n.Kind == NotificationKind.OfficeEmailChanged));
        Assert.Equal(OrganizationService.OfficeChangeEmailsADay, _sent.To(_dimitra.Email!).Count);
        // Office was the old address on changes 1, 3, 5 and 7; the other one on 2, 4 and 6.
        Assert.Equal(OrganizationService.OfficeChangeEmailsADay, _sent.To(Office).Count);
        Assert.Equal(3, _sent.To(other).Count);

        _clock.Advance(TimeSpan.FromDays(1));
        _sent.Clear();
        Assert.True((await _organizations.SaveOfficeEmailAsync(_athens, Office, _eleni.Id)).Succeeded);
        await Worker().SendDueAsync();
        Assert.Single(_sent.To(_dimitra.Email!));
        Assert.Single(_sent.To(other));
    }
}
