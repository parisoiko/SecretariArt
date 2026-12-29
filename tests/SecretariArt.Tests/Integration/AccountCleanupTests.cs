using System.Data.Common;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SecretariArt.Data;
using SecretariArt.Data.Migrations;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.Tests.Components;

namespace SecretariArt.Tests.Integration;

// Membership history and clean-up, step 2: accounts nobody confirmed go after 14 days (owner, Q1 A), unless a link was
// sent to them in the last 2 days or they hold anything; a confirmed account never goes. Its own app on a ManualClock,
// so 14 days pass in a moment; the tests call the clean-up themselves (the nightly worker is off in tests).
public sealed class AccountCleanupTests(AccountCleanupTests.App factory) : IClassFixture<AccountCleanupTests.App>, IDisposable
{
    public sealed class App : SecretariArtFactory
    {
        public ManualClock Clock { get; } = new();
        public BeforeDeleteHook Hook { get; } = new();
        public CapturedLogs Logs { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureLogging(logging => logging.AddProvider(Logs));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(Clock);
                services.ConfigureDbContext<SecretariArtDbContext>(options => options.AddInterceptors(Hook));
            });
        }
    }

    // Runs `Before` once, just before the next DELETE on the accounts table reaches the database: what a link stamp or
    // a confirmation could do at that very moment, after the clean-up read its candidates.
    public sealed class BeforeDeleteHook : DbCommandInterceptor
    {
        private Func<DbCommand, Task>? _before;

        public void Before(Func<DbCommand, Task> run) => _before = run;

        public void Clear() => _before = null;

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.TrimStart().StartsWith("DELETE", StringComparison.Ordinal) && command.CommandText.Contains("\"AspNetUsers\"")
                && Interlocked.Exchange(ref _before, null) is { } run)
            {
                await run(command);
            }
            return result;
        }
    }

    public void Dispose() => factory.Hook.Clear();

    private static readonly TimeSpan Days14 = TimeSpan.FromDays(AccountCleanupSettings.DefaultUnconfirmedDays);

    private ApplicationUser? Account(string email) => factory.Query(db => db.Users.AsNoTracking().SingleOrDefault(u => u.Email == email));

    private bool Exists(string email) => Account(email) != null;

    private async Task<AccountCleanupResult> CleanUpAsync()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IUnconfirmedAccountCleanup>().RunAsync();
    }

    // An account made through the real Register page, not confirmed, its confirmation sent (and stamped).
    private async Task<string> RegisteredAsync(string name)
    {
        string email = $"{name.ToLowerInvariant()}.{Guid.NewGuid():N}@test.example";
        await EmailConfirmationTests.RegisterAsync(factory.CreateBrowser(), email, name);
        await factory.AccountEmailsSentAsync();
        factory.Emails.Clear();
        return email;
    }

    private void Update(string email, Func<IQueryable<ApplicationUser>, int> update) =>
        factory.Query(db => update(db.Users.Where(u => u.Email == email)));

    private async Task SendAsync(AccountEmailKind kind, string email)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AccountEmailSender>().SendAsync(new AccountEmailRequest(kind, email, "http://localhost"));
    }

    // ---- What goes ----

    // Past 14 days with no link in the last 2: removed, and the database takes what hangs off it (Identity's rows, email
    // preferences, a calendar link: none can normally exist for such an account, but if they do they go with it).
    [Fact]
    public async Task PastFourteenDays_IsRemoved_WithEverythingTiedToIt()
    {
        string email = await RegisteredAsync("Gone");
        string id = Account(email)!.Id;
        factory.Query(db =>
        {
            db.UserClaims.Add(new IdentityUserClaim<string> { UserId = id, ClaimType = "test", ClaimValue = "x" });
            db.UserTokens.Add(new IdentityUserToken<string> { UserId = id, LoginProvider = "test", Name = "t", Value = "v" });
            db.EmailPreferences.Add(new EmailPreference { UserId = id, Kind = NotificationKind.ClassChanged, TurnedOffAt = factory.UtcNow });
            db.CalendarFeeds.Add(new CalendarFeed { UserId = id, Token = CalendarFeedService.NewToken(), CreatedAt = factory.UtcNow });
            return db.SaveChanges();
        });

        factory.Clock.Advance(Days14 + TimeSpan.FromMinutes(1));
        AccountCleanupResult result = await CleanUpAsync();

        Assert.False(Exists(email));
        Assert.True(result.Removed >= 1);
        Assert.Equal(0, factory.Query(db => db.UserClaims.Count(c => c.UserId == id) + db.UserTokens.Count(t => t.UserId == id)
            + db.EmailPreferences.Count(p => p.UserId == id) + db.CalendarFeeds.Count(f => f.UserId == id)));
    }

    // 14 days to the minute: one minute short it stays, one minute past it goes.
    [Fact]
    public async Task OneMinuteShortOfFourteenDays_Stays_OneMinutePast_Goes()
    {
        string email = await RegisteredAsync("Almost");

        factory.Clock.Advance(Days14 - TimeSpan.FromMinutes(1));
        await CleanUpAsync();
        Assert.True(Exists(email));

        factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await CleanUpAsync();
        Assert.False(Exists(email));
    }

    // ---- What never goes ----

    // A confirmed account is never removed, however old, even one whose link times say it could.
    [Fact]
    public async Task AConfirmedAccount_NeverGoes_HoweverOld()
    {
        string email = await RegisteredAsync("Confirmed");
        Update(email, users => users.ExecuteUpdate(set => set.SetProperty(u => u.EmailConfirmed, true)));

        factory.Clock.Advance(TimeSpan.FromDays(400));
        await CleanUpAsync();

        Assert.True(Exists(email));
    }

    // An unconfirmed account with no creation time (none was ever recorded) is never judged on a guess: a plain
    // "CreatedAt < cutoff" never matches an empty one.
    [Fact]
    public async Task AnAccountWithNoCreationTime_NeverGoes()
    {
        string email = await RegisteredAsync("Undated");
        Update(email, users => users.ExecuteUpdate(set => set.SetProperty(u => u.CreatedAt, (DateTime?)null).SetProperty(u => u.LastAccountLinkAt, (DateTime?)null)));

        factory.Clock.Advance(TimeSpan.FromDays(60));
        await CleanUpAsync();

        Assert.True(Exists(email));
    }

    // A link sent yesterday (Send the link again, on day 14) keeps the account until 2 days after it.
    [Fact]
    public async Task ALinkSentYesterday_KeepsTheAccount_TwoDaysFromThatLink()
    {
        string email = await RegisteredAsync("Lately");
        factory.Clock.Advance(Days14);
        await factory.CreateBrowser().SubmitFormAsync("/account/resend-confirmation", "/account/resend-confirmation", new() { ["Input.Email"] = email });
        await factory.AccountEmailsSentAsync();
        Assert.Single(factory.Emails.To(email));

        factory.Clock.Advance(TimeSpan.FromDays(1));
        await CleanUpAsync();
        Assert.True(Exists(email));

        factory.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        await CleanUpAsync();
        Assert.False(Exists(email));
    }

    // An account holding anything (made by hand here: it can't happen through the app) stays, and is counted as kept.
    [Theory]
    [InlineData("membership")]
    [InlineData("decided")]
    [InlineData("role")]
    [InlineData("organisation")]
    public async Task AnAccountHoldingSomething_Stays_AndIsCountedAsKept(string holds)
    {
        string email = await RegisteredAsync("Holding");
        string id = Account(email)!.Id;
        string? decidedBefore = null;
        factory.Query(db =>
        {
            int athens = db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id;
            string giorgos = db.Users.Single(u => u.Email == "giorgos@demo.secretariart.app").Id;
            switch (holds)
            {
                case "membership":
                    db.Memberships.Add(new Membership { UserId = id, OrganizationId = athens, Role = MembershipRole.Teacher, RequestedAt = factory.UtcNow });
                    break;
                case "decided":
                    // Someone else's membership names this account as the one who decided it.
                    Membership his = db.Memberships.Single(m => m.UserId == giorgos && m.OrganizationId == athens && m.Role == MembershipRole.Student);
                    decidedBefore = his.DecidedById;
                    his.DecidedById = id;
                    break;
                case "role":
                    db.UserRoles.Add(new IdentityUserRole<string> { UserId = id, RoleId = db.Roles.Single(r => r.Name == "PlatformAdmin").Id });
                    break;
                case "organisation":
                    db.Organizations.Add(new Organization { Name = $"Held {Guid.NewGuid():N}", City = "Volos", ContactEmail = email, RequestedById = id, RequestedAt = factory.UtcNow });
                    break;
            }
            return db.SaveChanges();
        });
        try
        {
            factory.Clock.Advance(Days14 + TimeSpan.FromHours(1));
            AccountCleanupResult result = await CleanUpAsync();

            Assert.True(Exists(email));
            Assert.True(result.Kept >= 1);
            Assert.Contains(factory.Logs.Lines, l => l.Contains("never-confirmed accounts; kept") && !l.Contains("kept 0 "));
        }
        finally
        {
            // Put the demo data back for the other tests, and let the account go.
            factory.Query(db =>
            {
                db.Memberships.Where(m => m.DecidedById == id).ExecuteUpdate(set => set.SetProperty(m => m.DecidedById, decidedBefore));
                db.Memberships.Where(m => m.UserId == id).ExecuteDelete();
                db.UserRoles.Where(r => r.UserId == id).ExecuteDelete();
                return db.Organizations.Where(o => o.RequestedById == id).ExecuteDelete();
            });
        }
    }

    // The seeded accounts (the platform admin, the demo people) are all confirmed: none goes, however long it waits.
    [Fact]
    public async Task SeededAccounts_NeverGo()
    {
        int seeded = factory.Query(db => db.Users.Count(u => u.Email!.EndsWith("@demo.secretariart.app")));
        factory.Clock.Advance(TimeSpan.FromDays(100));

        await CleanUpAsync();

        Assert.Equal(seeded, factory.Query(db => db.Users.Count(u => u.Email!.EndsWith("@demo.secretariart.app"))));
        Assert.True(factory.Query(db => db.Users.Any(u => u.Email == "platform@demo.secretariart.app")));
    }

    // ---- At the moment of deleting ----

    // The candidates were read, then a link was stamped (or the address confirmed) before the DELETE ran: the delete
    // repeats every condition, so the account stays and the link works.
    [Theory]
    [InlineData("stamp")]
    [InlineData("confirm")]
    public async Task ChangedAfterBeingRead_ButBeforeTheDelete_Stays(string change)
    {
        string email = await RegisteredAsync("Racing");
        string id = Account(email)!.Id;
        factory.Clock.Advance(Days14 + TimeSpan.FromHours(1));
        string column = change == "stamp" ? "LastAccountLinkAt = $now" : "EmailConfirmed = 1";
        factory.Hook.Before(async delete =>
        {
            using DbCommand update = delete.Connection!.CreateCommand();
            update.CommandText = $"UPDATE AspNetUsers SET {column} WHERE Id = $id";
            update.Parameters.Add(new SqliteParameter("$id", id));
            update.Parameters.Add(new SqliteParameter("$now", factory.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF")));
            await update.ExecuteNonQueryAsync();
        });

        await CleanUpAsync();

        Assert.True(Exists(email));
    }

    // ---- Live links always work ----

    // On day 14 and a half the person asks for the link again, then the night's clean-up runs: the account stays, and
    // the new link confirms it.
    [Fact]
    public async Task AConfirmationSentLate_StillConfirms_AfterTheCleanUp()
    {
        string email = await RegisteredAsync("Late");
        factory.Clock.Advance(Days14 + TimeSpan.FromHours(12));
        await SendAsync(AccountEmailKind.Confirmation, email);
        string link = BrowserExtensions.ConfirmationLink(Assert.Single(factory.Emails.To(email)));

        await CleanUpAsync();
        Assert.True(Exists(email));

        factory.Clock.Advance(TimeSpan.FromHours(1));
        await factory.CreateBrowser().ConfirmAsync(link);
        Assert.True(Account(email)!.EmailConfirmed);
    }

    // The same with Forgot password: the reset link chooses a password (which confirms the address) after the clean-up.
    [Fact]
    public async Task AResetSentLate_StillWorks_AfterTheCleanUp()
    {
        string email = await RegisteredAsync("Reset");
        factory.Clock.Advance(Days14 + TimeSpan.FromHours(12));
        await SendAsync(AccountEmailKind.PasswordReset, email);
        string reset = new Uri(WebUtility.HtmlDecode(Regex.Match(Assert.Single(factory.Emails.To(email)).Body, @"http\S+/account/reset-password\S+").Value)).PathAndQuery;

        await CleanUpAsync();
        Assert.True(Exists(email));

        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri("http://localhost" + reset).Query);
        await factory.CreateBrowser().SubmitFormAsync(reset, "/account/reset-password", new()
        {
            ["Input.Email"] = query["email"].ToString(), ["Input.Code"] = query["code"].ToString(),
            ["Input.Password"] = "Chosen!Late2026", ["Input.ConfirmPassword"] = "Chosen!Late2026",
        });
        Assert.True(Account(email)!.EmailConfirmed);
    }

    // ---- After the clean-up ----

    // The address is free again: Register answers "Check your email" as for anyone, sends a confirmation (not "you
    // already have an account"), and its link confirms the new account and signs in.
    [Fact]
    public async Task RegisteringAgain_AfterTheCleanUp_WorksAndConfirms()
    {
        string email = await RegisteredAsync("Again");
        string oldId = Account(email)!.Id;
        factory.Clock.Advance(Days14 + TimeSpan.FromHours(1));
        await CleanUpAsync();
        Assert.False(Exists(email));

        HttpClient browser = factory.CreateBrowser();
        HttpResponseMessage answer = await EmailConfirmationTests.RegisterAsync(browser, email, "Again");
        Assert.Contains("Check your email", WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync()));
        await factory.AccountEmailsSentAsync();

        EmailMessage message = Assert.Single(factory.Emails.To(email));
        Assert.Equal("Confirm your email address for SecretariArt", message.Subject);
        Assert.NotEqual(oldId, Account(email)!.Id);
        await browser.ConfirmAsync(BrowserExtensions.ConfirmationLink(message));
        Assert.True(Account(email)!.EmailConfirmed);
        Assert.Contains("Welcome, Again", WebUtility.HtmlDecode(await (await browser.SignInAsync(email)).Content.ReadAsStringAsync()));
    }

    // The log says how many, never whose: no address, name or id.
    [Fact]
    public async Task TheLog_HoldsCountsOnly()
    {
        string email = await RegisteredAsync("Logged");
        string id = Account(email)!.Id;
        factory.Clock.Advance(Days14 + TimeSpan.FromHours(1));
        int before = factory.Logs.Lines.Count;

        AccountCleanupResult result = await CleanUpAsync();

        List<string> lines = factory.Logs.Lines.Skip(before).ToList();
        Assert.False(Exists(email));
        Assert.Contains(lines, l => l.Contains($"Removed {result.Removed} never-confirmed accounts; kept {result.Kept} holding data."));
        Assert.DoesNotContain(lines, l => l.Contains(email, StringComparison.OrdinalIgnoreCase) || l.Contains(id) || l.Contains("Logged"));
    }

    // ---- The words ----

    // Check your email (after Register and after Send the link again) and the confirmation email say, for everyone,
    // that an unconfirmed sign-up is removed after 14 days, in the page's or the email's language.
    [Theory]
    [InlineData("en", "If you don't confirm your email address within 14 days, the sign-up is removed and you can simply register again.")]
    [InlineData("el", "Αν δεν επιβεβαιώσετε τη διεύθυνση email σας μέσα σε 14 ημέρες, η εγγραφή διαγράφεται και μπορείτε απλώς να εγγραφείτε ξανά.")]
    public async Task CheckYourEmail_AndTheConfirmationEmail_SayFourteenDays(string language, string sentence)
    {
        HttpClient browser = factory.CreateBrowser();
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        string email = $"words.{Guid.NewGuid():N}@test.example";

        string registered = WebUtility.HtmlDecode(await (await EmailConfirmationTests.RegisterAsync(browser, email, "Words")).Content.ReadAsStringAsync());
        await factory.AccountEmailsSentAsync();
        string resent = WebUtility.HtmlDecode(await (await browser.SubmitFormAsync("/account/resend-confirmation", "/account/resend-confirmation",
            new() { ["Input.Email"] = $"nobody.{Guid.NewGuid():N}@test.example" })).Content.ReadAsStringAsync());

        Assert.Contains(sentence, registered);
        Assert.Contains(sentence, resent);
        EmailMessage message = Assert.Single(factory.Emails.To(email));
        Assert.Contains(sentence, message.Body);
        Assert.Contains(sentence, WebUtility.HtmlDecode(message.HtmlBody));
    }
}

// The install clean-up (migration AccountCleanupAtInstall) deletes exactly what the nightly clean-up would, on the same
// accounts at the same moment, and nothing else. Run on SQLite with fixed cutoffs.
public sealed class AccountCleanupAtInstallTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
    }

    // Accounts of every kind; the names say what each is.
    private static SecretariArtDbContext Seeded(SqliteConnection connection)
    {
        var db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        ApplicationUser User(string name, bool confirmed, double? createdDaysAgo, double? linkDaysAgo) => new()
        {
            Id = name, UserName = $"{name}@test.example", Email = $"{name}@test.example", FirstName = name, EmailConfirmed = confirmed,
            CreatedAt = createdDaysAgo is { } c ? Now.AddDays(-c) : null,
            LastAccountLinkAt = linkDaysAgo is { } l ? Now.AddDays(-l) : null,
        };
        db.Users.AddRange(
            User("old", false, 15, 15),
            User("oldNoLink", false, 15, null),
            User("oldLinkThreeDaysAgo", false, 20, 3),
            User("oldLinkYesterday", false, 20, 1),
            User("thirteenDays", false, 13, 13),
            User("noCreatedAt", false, null, null),
            User("confirmedOld", true, 400, 400),
            User("confirmedNoCreatedAt", true, null, null),
            User("member", false, 30, 30),
            User("requester", false, 30, 30),
            User("platform", false, 30, 30),
            User("decider", false, 30, 30),
            User("admin", true, 30, null));
        db.Roles.Add(new IdentityRole("PlatformAdmin") { Id = "role" });
        db.SaveChanges();
        var school = new Organization { Name = "School", City = "Athens", ContactEmail = "s@test.example", RequestedById = "requester", RequestedAt = Now, Status = OrganizationStatus.Active };
        db.Organizations.Add(school);
        db.SaveChanges();
        db.Memberships.AddRange(
            new Membership { UserId = "member", OrganizationId = school.Id, Role = MembershipRole.Student, RequestedAt = Now, Status = MembershipStatus.Removed },
            new Membership { UserId = "admin", OrganizationId = school.Id, Role = MembershipRole.Admin, RequestedAt = Now, DecidedById = "decider" });
        db.UserRoles.Add(new IdentityUserRole<string> { UserId = "platform", RoleId = "role" });
        db.UserClaims.Add(new IdentityUserClaim<string> { UserId = "old", ClaimType = "c", ClaimValue = "v" });
        db.SaveChanges();
        db.ChangeTracker.Clear();
        return db;
    }

    private static string Literal(DateTime utc) => $"'{utc:yyyy-MM-dd HH:mm:ss}'";

    [Fact]
    public async Task TheMigrationsSql_DeletesWhatTheCodeWould_AndNothingElse()
    {
        using var forMigration = new SqliteConnection("DataSource=:memory:");
        using var forCode = new SqliteConnection("DataSource=:memory:");
        forMigration.Open();
        forCode.Open();
        using SecretariArtDbContext migrated = Seeded(forMigration);
        using SecretariArtDbContext cleaned = Seeded(forCode);

        migrated.Database.ExecuteSqlRaw(AccountCleanupAtInstall.Sql(
            Literal(Now.AddDays(-AccountCleanupAtInstall.UnconfirmedDays)), Literal(Now.AddDays(-AccountCleanupAtInstall.LinkWindowDays))));
        await new UnconfirmedAccountCleanup(cleaned, Options.Create(new AccountCleanupSettings()), new FixedClock(Now),
            NullLogger<UnconfirmedAccountCleanup>.Instance).RunAsync();

        List<string> left = migrated.Users.Select(u => u.Id).OrderBy(i => i).ToList();
        Assert.Equal(cleaned.Users.Select(u => u.Id).OrderBy(i => i).ToList(), left);
        Assert.Equal(
            new[] { "admin", "confirmedNoCreatedAt", "confirmedOld", "decider", "member", "noCreatedAt", "oldLinkYesterday", "platform", "requester", "thirteenDays" }
                .OrderBy(i => i),
            left);
        // Identity's rows went with the account; nothing else was touched.
        Assert.Equal(0, migrated.UserClaims.Count());
        Assert.Equal(2, migrated.Memberships.Count());
        Assert.Equal(1, migrated.Organizations.Count());
        Assert.Equal(1, migrated.UserRoles.Count());

        // The values the migration uses are the code's defaults, and Up runs exactly this SQL with SQL Server's UTC "now".
        Assert.Equal(AccountCleanupSettings.DefaultUnconfirmedDays, AccountCleanupAtInstall.UnconfirmedDays);
        Assert.Equal(UnconfirmedAccountCleanup.LinkWindow, TimeSpan.FromDays(AccountCleanupAtInstall.LinkWindowDays));
        var builder = new Microsoft.EntityFrameworkCore.Migrations.MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
        var up = typeof(AccountCleanupAtInstall).GetMethod("Up", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        up.Invoke(new AccountCleanupAtInstall(), [builder]);
        var sql = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(Assert.Single(builder.Operations));
        Assert.Equal(AccountCleanupAtInstall.SqlServerSql, sql.Sql);
        Assert.Contains("DATEADD(day, -14, SYSUTCDATETIME())", sql.Sql);
        Assert.Contains("DATEADD(day, -2, SYSUTCDATETIME())", sql.Sql);
    }
}
