using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Services;

// Email notifications step 5 (owner, Q3 A): class emails and receipts can be turned off, on My account or from a
// link in the email; payment reminders, new charges and account and membership emails can't. One list per person for
// all their schools. The bell keeps everything. Giorgos teaches and studies at Athens; Maria only studies there.
public sealed class EmailPreferenceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly NotificationService _notifications;
    private readonly EmailPreferenceService _preferences;
    private readonly int _athens;
    private readonly ApplicationUser _giorgos, _maria;

    // What the owner chose: these can be turned off, every other emailed kind can't. Changing it is a product decision.
    private static readonly NotificationKind[] Optional =
    [
        NotificationKind.ClassChanged, NotificationKind.TeachingChanged, NotificationKind.CheckInCancelled,
        NotificationKind.PaymentReceived, NotificationKind.ChargeWaived,
    ];

    public EmailPreferenceTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
        _notifications = TestEmail.Notifications(_db, _clock);
        _preferences = TestEmail.Preferences(_db, _clock);

        _giorgos = AddUser("Giorgos");
        _maria = AddUser("Maria");
        var athens = new Organization
        {
            Name = "Athens Drama School", City = "Athens", ContactEmail = "x@test.example", Status = OrganizationStatus.Active,
            InviteCode = "ATHENS", RequestedById = _giorgos.Id,
        };
        _db.Organizations.Add(athens);
        _db.SaveChanges();
        _athens = athens.Id;
        foreach (ApplicationUser student in new[] { _giorgos, _maria })
        {
            _db.Memberships.Add(new Membership { UserId = student.Id, OrganizationId = _athens, Role = MembershipRole.Student, Status = MembershipStatus.Active });
        }
        _db.Memberships.Add(new Membership { UserId = _giorgos.Id, OrganizationId = _athens, Role = MembershipRole.Teacher, Status = MembershipStatus.Active });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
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

    private async Task NotifyAsync(NotificationKind kind, params ApplicationUser[] people)
    {
        await _notifications.AddAsync(people.Select(p => p.Id), _athens, kind, Wording.Same("Athens Drama School: something of yours changed."), "/schedule");
        await _db.SaveChangesAsync();
    }

    private List<OutgoingEmail> Outbox() => _db.OutgoingEmails.AsNoTracking().OrderBy(e => e.Id).ToList();

    private List<NotificationKind> Stored(ApplicationUser user) =>
        _db.EmailPreferences.AsNoTracking().Where(p => p.UserId == user.Id).Select(p => p.Kind).ToList().Order().ToList();

    private static Dictionary<string, string> Headers(OutgoingEmail email) =>
        email.Headers == null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(email.Headers)!;

    // The token in the footer's turn-off link of an email (the plain-text part).
    private static string TokenIn(OutgoingEmail email)
    {
        Match link = Regex.Match(email.Body!, @"/emails/turn-off\?token=([^\s]+)");
        Assert.True(link.Success, "The email has no turn-off link.");
        return Uri.UnescapeDataString(link.Groups[1].Value);
    }

    // ---- Which kinds can be turned off ----

    [Fact]
    public void EveryEmailedKind_IsClassified_AndOnlyClassEmailsAndReceiptsCanBeTurnedOff()
    {
        foreach (NotificationKind kind in Enum.GetValues<NotificationKind>())
        {
            if (NotificationEmails.For(kind) is not NotificationEmail how)
            {
                Assert.False(NotificationEmails.CanTurnOff(kind));
                Assert.DoesNotContain(NotificationEmails.Settings, s => s.Kind == kind);
                continue;
            }
            Assert.Equal(Optional.Contains(kind), how.Setting.CanTurnOff);
            var words = how.Setting.Words(TestCulture.English);
            Assert.False(string.IsNullOrWhiteSpace(words.Label) || string.IsNullOrWhiteSpace(words.Topic)
                         || string.IsNullOrWhiteSpace(words.Note), $"{kind} has no words for the settings.");
            Assert.Contains(NotificationEmails.Settings, s => s.Kind == kind);
        }
        Assert.Contains(NotificationKind.PaymentReminder, NotificationEmails.Settings.Where(s => !s.Setting.CanTurnOff).Select(s => s.Kind));
        Assert.Contains(NotificationKind.NewCharge, NotificationEmails.Settings.Where(s => !s.Setting.CanTurnOff).Select(s => s.Kind));
    }

    // ---- My account ----

    [Fact]
    public async Task Settings_SaveAndLoad_ForAllTheirSchools()
    {
        Assert.Empty(await _preferences.TurnedOffAsync(_giorgos.Id));

        ServiceResult saved = await _preferences.SaveAsync(_giorgos.Id, [nameof(NotificationKind.PaymentReceived), nameof(NotificationKind.CheckInCancelled)]);

        Assert.True(saved.Succeeded, saved.Error);
        Assert.Equal([NotificationKind.ClassChanged, NotificationKind.TeachingChanged, NotificationKind.ChargeWaived],
            (await _preferences.TurnedOffAsync(_giorgos.Id)).Order());
        Assert.Empty(await _preferences.TurnedOffAsync(_maria.Id));

        // Ticking them again turns them back on; nothing else changes.
        Assert.True((await _preferences.SaveAsync(_giorgos.Id, Optional.Select(k => k.ToString()).ToList())).Succeeded);
        Assert.Empty(Stored(_giorgos));
    }

    [Fact]
    public async Task CompulsoryKinds_CantBeTurnedOff_EvenByACraftedPost()
    {
        // Nothing ticked, and compulsory kinds left out of the post (they have no boxes): only the optional ones go off.
        Assert.True((await _preferences.SaveAsync(_giorgos.Id, [])).Succeeded);
        Assert.Equal(Optional.Order(), Stored(_giorgos));

        // A compulsory kind posted as "wanted" changes nothing either.
        Assert.True((await _preferences.SaveAsync(_giorgos.Id, [nameof(NotificationKind.PaymentReminder)])).Succeeded);
        Assert.Equal(Optional.Order(), Stored(_giorgos));

        await NotifyAsync(NotificationKind.PaymentReminder, _giorgos);
        Assert.Equal(NotificationKind.PaymentReminder, Assert.Single(Outbox()).Kind);
    }

    [Theory]
    [InlineData("Nope")]
    [InlineData("4")]
    [InlineData("classchanged")]
    [InlineData(nameof(NotificationKind.General))]
    [InlineData(nameof(NotificationKind.AdminNotice))]
    public async Task Settings_RefuseAKindThatIsntListed_UnderTheBoxes_AndChangeNothing(string crafted)
    {
        Assert.True((await _preferences.SaveAsync(_giorgos.Id, [nameof(NotificationKind.ClassChanged)])).Succeeded);
        List<NotificationKind> before = Stored(_giorgos);

        ServiceResult refused = await _preferences.SaveAsync(_giorgos.Id, [crafted]);

        Assert.False(refused.Succeeded);
        Assert.Equal((Messages.ChooseAnOption, nameof(EmailSettingsViewModel.Receive)), (refused.Error, refused.Field));
        Assert.Equal(before, Stored(_giorgos));
    }

    [Fact]
    public async Task GroupsYouTeach_IsOfferedOnlyToTeachers_AndAPostWithoutItKeepsWhatsStored()
    {
        Assert.Equal(Optional, await _preferences.ChoicesAsync(_giorgos.Id));
        Assert.Equal(Optional.Except([NotificationKind.TeachingChanged]), await _preferences.ChoicesAsync(_maria.Id));

        // Nothing ticked: her four boxes go off, the one she has no box for stays on.
        Assert.True((await _preferences.SaveAsync(_maria.Id, [])).Succeeded);
        Assert.DoesNotContain(NotificationKind.TeachingChanged, Stored(_maria));
        Assert.Equal(4, Stored(_maria).Count);

        // Turned off earlier (she taught then, or from an email's link): the box comes back so she can turn it on.
        Assert.True((await _preferences.TurnOffAsync(TestEmail.TurnOffTokens().Create(_maria.Id, NotificationKind.TeachingChanged))).Succeeded);
        Assert.Contains(NotificationKind.TeachingChanged, await _preferences.ChoicesAsync(_maria.Id));
        Assert.True((await _preferences.SaveAsync(_maria.Id, [nameof(NotificationKind.TeachingChanged)])).Succeeded);
        Assert.DoesNotContain(NotificationKind.TeachingChanged, Stored(_maria));
        Assert.DoesNotContain(NotificationKind.TeachingChanged, await _preferences.ChoicesAsync(_maria.Id));
    }

    // Two saves at once (the one-click link posted twice by a mail provider): the second's insert breaks the key, and
    // it reads again what the first stored, keeping whatever else its context tracks.
    [Fact]
    public async Task TwoTurnOffsAtOnce_BothSucceed_WithOneRow()
    {
        string token = TestEmail.TurnOffTokens().Create(_giorgos.Id, NotificationKind.ClassChanged);
        await using var other = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        await using var slower = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection)
            .AddInterceptors(new RaceBeforeSave(async _ =>
            {
                Assert.True((await TestEmail.Preferences(other, _clock).TurnOffAsync(token)).Succeeded);
                return true;
            })).Options);
        Organization tracked = slower.Organizations.Single(o => o.Id == _athens);

        Assert.True((await TestEmail.Preferences(slower, _clock).TurnOffAsync(token)).Succeeded);

        Assert.Equal([NotificationKind.ClassChanged], Stored(_giorgos));
        // Only the preference rows were forgotten.
        Assert.Equal(Microsoft.EntityFrameworkCore.EntityState.Unchanged, slower.Entry(tracked).State);
    }

    // ---- Sending ----

    [Fact]
    public async Task ATurnedOffKind_StillRingsTheBell_ButQueuesNoEmail()
    {
        Assert.True((await _preferences.SaveAsync(_giorgos.Id, Optional.Except([NotificationKind.ClassChanged]).Select(k => k.ToString()).ToList())).Succeeded);

        await NotifyAsync(NotificationKind.ClassChanged, _giorgos, _maria);

        Assert.Equal(new[] { _giorgos.Id, _maria.Id }.Order(), _db.Notifications.Select(n => n.UserId).ToList().Order());
        Assert.Equal(_maria.Id, Assert.Single(Outbox()).UserId);

        // Other kinds still go to him.
        await NotifyAsync(NotificationKind.PaymentReceived, _giorgos);
        Assert.Contains(Outbox(), e => e.UserId == _giorgos.Id && e.Kind == NotificationKind.PaymentReceived);
    }

    [Fact]
    public async Task ATurnedOffKind_IsSkippedForManyPeopleAtOnce_Too()
    {
        Assert.True((await _preferences.SaveAsync(_maria.Id, [])).Succeeded);

        await _notifications.AddEachAsync(_athens, NotificationKind.CheckInCancelled, "/schedule?tab=book",
            [new PersonalNotice(_giorgos.Id, Wording.Same("Athens Drama School: your check-in was cancelled.")), new PersonalNotice(_maria.Id, Wording.Same("Athens Drama School: yours too."))]);
        await _db.SaveChangesAsync();

        Assert.Equal(2, _db.Notifications.Count());
        Assert.Equal(_giorgos.Id, Assert.Single(Outbox()).UserId);
    }

    // There should never be one (the service stores only optional kinds), but if a row for a compulsory kind were
    // there (written by hand, or a kind the owner later makes compulsory), the email still goes.
    [Fact]
    public async Task AStoredRowForACompulsoryKind_ChangesNothing()
    {
        _db.EmailPreferences.Add(new EmailPreference { UserId = _giorgos.Id, Kind = NotificationKind.PaymentReminder, TurnedOffAt = DateTime.UtcNow });
        _db.SaveChanges();

        await NotifyAsync(NotificationKind.PaymentReminder, _giorgos);

        Assert.Single(Outbox());
        Assert.Empty(await _preferences.TurnedOffAsync(_giorgos.Id));
    }

    [Fact]
    public async Task OptionalEmails_CarryATurnOffLinkAndTheOneClickHeaders_CompulsoryOnesOnlyTheSettingsLink()
    {
        await NotifyAsync(NotificationKind.ClassChanged, _giorgos);
        await NotifyAsync(NotificationKind.PaymentReminder, _giorgos);
        OutgoingEmail optional = Outbox()[0], compulsory = Outbox()[1];

        string token = TokenIn(optional);
        string page = $"{TestEmail.PublicUrl}/emails/turn-off?token={Uri.EscapeDataString(token)}";
        string oneClick = $"{TestEmail.PublicUrl}/emails/turn-off/one-click?token={Uri.EscapeDataString(token)}";
        Assert.Contains($"\nTurn off emails about class changes: {page}\nEmail settings: {TestEmail.PublicUrl}/account/emails\n", optional.Body);
        Assert.Contains($"href=\"{page.Replace("&", "&amp;")}\"", optional.HtmlBody);
        Assert.Contains(">Turn off emails about class changes</a>", optional.HtmlBody);
        Assert.Equal(new Dictionary<string, string>
        {
            ["List-Unsubscribe"] = $"<{oneClick}>",
            ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
        }, Headers(optional));

        Assert.Empty(Headers(compulsory));
        Assert.DoesNotContain("turn-off", compulsory.Body + compulsory.HtmlBody);
        Assert.Contains($"\nManage your email settings: {TestEmail.PublicUrl}/account/emails\n", compulsory.Body);
        Assert.Contains(">Manage your email settings</a>", compulsory.HtmlBody);

        // The headers reach the message the worker sends.
        Assert.Equal("List-Unsubscribe=One-Click", EmailOutboxSender.Message(optional).Headers!["List-Unsubscribe-Post"]);
    }

    [Fact]
    public async Task WithoutAnAddressForTheSite_ThereAreNoLinksOrHeaders()
    {
        NotificationService noAddress = TestEmail.Notifications(_db, _clock, publicUrl: null);
        await noAddress.AddAsync([_giorgos.Id], _athens, NotificationKind.ClassChanged, Wording.Same("Athens Drama School: a change."), "/schedule");
        await _db.SaveChangesAsync();

        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Null(email.Headers);
        Assert.DoesNotContain("turn-off", email.Body);
        Assert.DoesNotContain("Email settings", email.Body);
    }

    // ---- The link in the email ----

    [Fact]
    public async Task TheLinkInAnEmail_TurnsOffOnlyThatKind_ForOnlyThatPerson()
    {
        await NotifyAsync(NotificationKind.PaymentReceived, _giorgos, _maria);
        string his = TokenIn(Outbox().Single(e => e.UserId == _giorgos.Id));

        TurnOffLink? link = await _preferences.ReadLinkAsync(his);
        Assert.Equal((_giorgos.Id, NotificationKind.PaymentReceived, false), (link?.UserId, link?.Kind, link?.AlreadyOff));

        ServiceResult done = await _preferences.TurnOffAsync(his);

        Assert.True(done.Succeeded, done.Error);
        Assert.Equal("You won't get emails about payments received any more. They'll still be under the bell when you sign in.", done.Message);
        Assert.Equal([NotificationKind.PaymentReceived], Stored(_giorgos));
        Assert.Empty(Stored(_maria));
        Assert.True((await _preferences.ReadLinkAsync(his))!.AlreadyOff);

        // Pressed again (or posted twice by the mail program): still fine, still one row.
        Assert.True((await _preferences.TurnOffAsync(his)).Succeeded);
        Assert.Equal([NotificationKind.PaymentReceived], Stored(_giorgos));
    }

    [Fact]
    public async Task ReadingALink_ChangesNothing()
    {
        string token = TestEmail.TurnOffTokens().Create(_giorgos.Id, NotificationKind.ClassChanged);

        Assert.NotNull(await _preferences.ReadLinkAsync(token));
        Assert.NotNull(await _preferences.ReadLinkAsync(token));

        Assert.Empty(Stored(_giorgos));
    }

    public static TheoryData<string> BrokenTokens()
    {
        EmailTurnOffTokens tokens = TestEmail.TurnOffTokens();
        string good = tokens.Create("someone", NotificationKind.ClassChanged);
        // One character changed in the middle (the signature no longer matches), and the end cut off.
        char swapped = good[good.Length / 2] == 'A' ? 'B' : 'A';
        return
        [
            good[..(good.Length / 2)] + swapped + good[(good.Length / 2 + 1)..],
            good[..^4],
            "",
            "not-a-token",
            new string('A', 5000),
        ];
    }

    [Theory]
    [MemberData(nameof(BrokenTokens))]
    public async Task AChangedOrMadeUpToken_IsRefused(string token)
    {
        Assert.Null(await _preferences.ReadLinkAsync(token));
        ServiceResult refused = await _preferences.TurnOffAsync(token);
        Assert.Equal((false, "This link doesn't work. To choose which emails you get, sign in and open Emails on My account."), (refused.Succeeded, refused.Error));
        Assert.Empty(_db.EmailPreferences);
    }

    [Fact]
    public async Task ATokenForAKindThatCantBeTurnedOff_IsRefused()
    {
        // Signed by us, but for a payment reminder: no email of ours carries one, and the service refuses it anyway.
        string token = TestEmail.TurnOffTokens().Create(_giorgos.Id, NotificationKind.PaymentReminder);

        Assert.Null(await _preferences.ReadLinkAsync(token));
        Assert.False((await _preferences.TurnOffAsync(token)).Succeeded);
        Assert.Empty(_db.EmailPreferences);
    }

    [Fact]
    public async Task ATokenMadeForAnotherPurpose_IsRefused()
    {
        // The same keys, the same words inside, but another purpose (as a flash message cookie, or a password reset,
        // would be): not a turn-off token.
        var provider = new EphemeralDataProtectionProvider();
        var ours = new EmailTurnOffTokens(provider);
        string other = provider.CreateProtector("SecretariArt.FlashMessages").Protect($"{_giorgos.Id}\n{NotificationKind.ClassChanged}");

        Assert.Null(ours.Read(other));
        Assert.NotNull(ours.Read(ours.Create(_giorgos.Id, NotificationKind.ClassChanged)));
        // And a token from other keys (another deployment) isn't ours either.
        Assert.Null(await _preferences.ReadLinkAsync(ours.Create(_giorgos.Id, NotificationKind.ClassChanged)));
    }

    [Fact]
    public async Task ATokenForAnAccountThatNoLongerExists_IsRefused()
    {
        string token = TestEmail.TurnOffTokens().Create("deleted-user", NotificationKind.ClassChanged);

        Assert.Null(await _preferences.ReadLinkAsync(token));
        Assert.False((await _preferences.TurnOffAsync(token)).Succeeded);
        Assert.Empty(_db.EmailPreferences);
    }
}
