using System.Data.Common;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SecretariArt.Data;
using SecretariArt.Data.Migrations;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.Tests.Components;

namespace SecretariArt.Tests.Integration;

// Membership history and clean-up, step 1: when an account was made (CreatedAt) and when an account email last carried
// a link to it (LastAccountLinkAt), which the nightly clean-up of never-confirmed accounts (step 2) will go by. Its own
// app on a ManualClock, so every time stamped can be compared exactly.
public sealed class AccountTimesTests(AccountTimesTests.App factory) : IClassFixture<AccountTimesTests.App>, IDisposable
{
    public sealed class App : SecretariArtFactory
    {
        public ManualClock Clock { get; } = new();
        public LinkStampHook Hook { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(Clock);
                services.ConfigureDbContext<SecretariArtDbContext>(options => options.AddInterceptors(Hook));
            });
        }
    }

    // Runs `Before` once, just before the next link stamp (the conditional update) reaches the database: to hold it
    // back, or to delete the account at that very moment.
    public sealed class LinkStampHook : DbCommandInterceptor
    {
        private Func<DbCommand, Task>? _before;

        public void Before(Func<DbCommand, Task> run) => _before = run;

        private TaskCompletionSource? _held;

        // Holds the next stamp back until the returned source is set (or Clear runs).
        public TaskCompletionSource Hold()
        {
            var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _held = held;
            Reached = reached.Task;
            Before(_ =>
            {
                reached.TrySetResult();
                return held.Task;
            });
            return held;
        }

        // Done once the held stamp is waiting here. The tests share one SQLite connection with the app, so a test must
        // not read while the email worker is still mid-query before its stamp (SQLite refuses: "active statements").
        public Task Reached { get; private set; } = Task.CompletedTask;

        // Forgets a callback that never ran and lets a held stamp go, so nothing is left for the next test.
        public void Clear()
        {
            _before = null;
            Interlocked.Exchange(ref _held, null)?.TrySetResult();
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.TrimStart().StartsWith("UPDATE", StringComparison.Ordinal) && command.CommandText.Contains("\"LastAccountLinkAt\"")
                && Interlocked.Exchange(ref _before, null) is { } run)
            {
                await run(command);
            }
            return result;
        }
    }

    // The hook is shared by the whole class: a test that failed before its stamp ran must not leave its callback for
    // the next one (holding its stamp for ever, or deleting its account).
    public void Dispose() => factory.Hook.Clear();

    private DateTime Now => factory.Clock.GetUtcNow().UtcDateTime;

    private ApplicationUser Account(string email) => factory.Query(db => db.Users.AsNoTracking().Single(u => u.Email == email));

    // An account made through the real Register page, not confirmed; the clock then moved on, so later stamps differ.
    private async Task<string> RegisteredAsync(string name)
    {
        string email = $"{name.ToLowerInvariant()}.{Guid.NewGuid():N}@test.example";
        await EmailConfirmationTests.RegisterAsync(factory.CreateBrowser(), email, name);
        await factory.AccountEmailsSentAsync();
        factory.Emails.Clear();
        factory.Clock.Advance(TimeSpan.FromHours(1));
        return email;
    }

    private void MarkConfirmed(string email) =>
        factory.Query(db => db.Users.Where(u => u.Email == email).ExecuteUpdate(set => set.SetProperty(u => u.EmailConfirmed, true)));

    private async Task SendAsync(AccountEmailKind kind, string email)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AccountEmailSender>().SendAsync(new AccountEmailRequest(kind, email, "http://localhost"));
    }

    // ---- When an account starts ----

    // Register stamps the new account with the app's clock; its confirmation is sent (and stamped) after the page has
    // answered: the page doesn't wait for the stamp, so Register takes no longer than before for any address.
    [Fact]
    public async Task Register_StampsCreatedAt_AndTheLinkIsStampedAfterThePageAnswers()
    {
        // The browser first: it starts the app (seeding and all), which mustn't count in the time the page has to answer.
        HttpClient browser = factory.CreateBrowser();
        TaskCompletionSource held = factory.Hook.Hold();
        DateTime registered = Now;
        string email = $"starts.{Guid.NewGuid():N}@test.example";

        // A page that waited for the held stamp would never answer: any limit shows it, so a generous one for a busy machine.
        Task<HttpResponseMessage> answering = EmailConfirmationTests.RegisterAsync(browser, email, "Starts");
        Assert.Same(answering, await Task.WhenAny(answering, Task.Delay(TimeSpan.FromSeconds(30))));
        Assert.Contains("Check your email", WebUtility.HtmlDecode(await (await answering).Content.ReadAsStringAsync()));

        await factory.Hook.Reached.WaitAsync(TimeSpan.FromSeconds(30));
        ApplicationUser account = Account(email);
        Assert.Equal(registered, account.CreatedAt);
        Assert.Null(account.LastAccountLinkAt);
        Assert.Empty(factory.Emails.To(email));

        held.SetResult();
        await factory.AccountEmailsSentAsync();

        Assert.Single(factory.Emails.To(email));
        account = Account(email);
        Assert.Equal(registered, account.CreatedAt);
        Assert.Equal(registered, account.LastAccountLinkAt);
    }

    // Registering an address that already has an account changes nothing on it but the link stamp of the email it
    // gets ("you already have an account", with a link to choose a new password).
    [Fact]
    public async Task Register_ATakenAddress_KeepsItsCreatedAt_AndStampsTheLinkItSends()
    {
        string email = await RegisteredAsync("Taken");
        DateTime? created = Account(email).CreatedAt;
        Assert.NotNull(created);
        factory.Clock.Advance(AccountEmailQueue.Gap);

        await EmailConfirmationTests.RegisterAsync(factory.CreateBrowser(), email, "Someone");
        await factory.AccountEmailsSentAsync();

        Assert.Single(factory.Emails.To(email));
        Assert.Equal(1, factory.Query(db => db.Users.Count(u => u.Email == email)));
        Assert.Equal(created, Account(email).CreatedAt);
        Assert.Equal(Now, Account(email).LastAccountLinkAt);
    }

    // The seeded accounts (the platform admin and the demo people) are stamped from the app's clock too.
    [Fact]
    public void SeededAccounts_HaveACreationTime()
    {
        List<ApplicationUser> seeded = factory.Query(db => db.Users.AsNoTracking().Where(u => u.Email!.EndsWith("@demo.secretariart.app")).ToList());
        Assert.Contains(seeded, u => u.Email == "platform@demo.secretariart.app");
        Assert.Contains(seeded, u => u.Email == "petros@demo.secretariart.app");
        Assert.All(seeded, u => Assert.NotNull(u.CreatedAt));
    }

    // ---- When a link was last sent ----

    // Every account email that carries a link stamps the account, each time with the clock as it is then.
    [Theory]
    [InlineData(AccountEmailKind.Confirmation, false)]
    [InlineData(AccountEmailKind.PasswordReset, false)]
    [InlineData(AccountEmailKind.PasswordReset, true)]
    [InlineData(AccountEmailKind.AlreadyRegistered, false)]
    [InlineData(AccountEmailKind.AlreadyRegistered, true)]
    public async Task EveryLinkSent_StampsTheAccount(AccountEmailKind kind, bool confirmed)
    {
        string email = await RegisteredAsync("Linked");
        if (confirmed)
        {
            MarkConfirmed(email);
        }
        DateTime? created = Account(email).CreatedAt;

        await SendAsync(kind, email);

        Assert.Single(factory.Emails.To(email));
        Assert.Equal(Now, Account(email).LastAccountLinkAt);
        Assert.Equal(created, Account(email).CreatedAt);

        factory.Clock.Advance(TimeSpan.FromDays(1));
        await SendAsync(kind, email);
        Assert.Equal(2, factory.Emails.To(email).Count);
        Assert.Equal(Now, Account(email).LastAccountLinkAt);
    }

    // A confirmation asked for an address already confirmed sends nothing, so it makes no link and stamps nothing.
    [Fact]
    public async Task NoEmail_NoStamp()
    {
        string email = await RegisteredAsync("Done");
        DateTime? stamped = Account(email).LastAccountLinkAt;
        MarkConfirmed(email);

        await SendAsync(AccountEmailKind.Confirmation, email);
        await SendAsync(AccountEmailKind.PasswordReset, $"nobody.{Guid.NewGuid():N}@test.example");

        Assert.Empty(factory.Emails.To(email));
        Assert.Equal(stamped, Account(email).LastAccountLinkAt);
    }

    // The account is deleted after it was looked up but before its link is stamped (what the clean-up of step 2 can
    // do at that moment): the stamp finds no row, and no email is sent, so nobody gets a link to an account that's gone.
    [Theory]
    [InlineData(AccountEmailKind.Confirmation)]
    [InlineData(AccountEmailKind.PasswordReset)]
    [InlineData(AccountEmailKind.AlreadyRegistered)]
    public async Task AnAccountGoneBeforeItsLink_GetsNoEmail(AccountEmailKind kind)
    {
        string email = await RegisteredAsync("Gone");
        string id = Account(email).Id;
        factory.Hook.Before(async stamp =>
        {
            using DbCommand delete = stamp.Connection!.CreateCommand();
            delete.CommandText = "DELETE FROM AspNetUsers WHERE Id = $id";
            delete.Parameters.Add(new SqliteParameter("$id", id));
            await delete.ExecuteNonQueryAsync();
        });

        await SendAsync(kind, email);

        Assert.Equal(0, factory.Query(db => db.Users.Count(u => u.Id == id)));
        Assert.Empty(factory.Emails.To(email));
    }

    // Identity saves an account by writing every column from its copy (Context.Update). A copy loaded before a link
    // was stamped and saved afterwards (a wrong password counted on Sign in at the same moment) must not put the old
    // stamp back, or the clean-up could take an account whose link was just sent. Nor can it change CreatedAt.
    [Fact]
    public async Task SavingAnOlderCopy_KeepsTheStampAndTheCreationTime()
    {
        string email = await RegisteredAsync("Stale");
        DateTime? created = Account(email).CreatedAt;
        using IServiceScope signIn = factory.Services.CreateScope();
        var users = signIn.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        ApplicationUser older = (await users.FindByEmailAsync(email))!;

        await SendAsync(AccountEmailKind.PasswordReset, email);
        DateTime sent = Now;
        older.CreatedAt = created!.Value.AddYears(-1);
        IdentityResult saved = await users.AccessFailedAsync(older);

        Assert.True(saved.Succeeded);
        ApplicationUser stored = Account(email);
        Assert.Equal(1, stored.AccessFailedCount);
        Assert.Equal(sent, stored.LastAccountLinkAt);
        Assert.Equal(created, stored.CreatedAt);
    }
}

// The migration's SQL for accounts made before step 1, run on SQLite with a fixed time: an account still waiting to be
// confirmed gets that moment as its creation time (owner, 28 Dec: it then goes 14 days later, never at once); a
// confirmed one keeps it empty; one that already has a time keeps it.
public sealed class AccountCreatedAndLinkTimesTests
{
    [Fact]
    public void WaitingAccounts_GetTheMomentItRuns_OthersAreLeftAlone()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using var db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        var already = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        db.Users.AddRange(
            new ApplicationUser { UserName = "waiting@test.example", Email = "waiting@test.example", FirstName = "Waiting" },
            new ApplicationUser { UserName = "done@test.example", Email = "done@test.example", FirstName = "Done", EmailConfirmed = true },
            new ApplicationUser { UserName = "new@test.example", Email = "new@test.example", FirstName = "New", CreatedAt = already });
        db.SaveChanges();

        db.Database.ExecuteSqlRaw(AccountCreatedAndLinkTimes.Sql("'2026-12-28 10:00:00'"));

        db.ChangeTracker.Clear();
        Dictionary<string, ApplicationUser> users = db.Users.ToDictionary(u => u.FirstName);
        Assert.Equal(new DateTime(2026, 12, 28, 10, 0, 0), users["Waiting"].CreatedAt);
        Assert.Null(users["Done"].CreatedAt);
        Assert.Equal(already, users["New"].CreatedAt);
        Assert.All(users.Values, u => Assert.Null(u.LastAccountLinkAt));

        // And it is what the migration runs, with SQL Server's UTC "now".
        var builder = new Microsoft.EntityFrameworkCore.Migrations.MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
        var up = typeof(AccountCreatedAndLinkTimes).GetMethod("Up", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        up.Invoke(new AccountCreatedAndLinkTimes(), [builder]);
        var sql = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(builder.Operations.Last());
        Assert.Equal(AccountCreatedAndLinkTimes.Sql("SYSUTCDATETIME()"), sql.Sql);
    }
}
