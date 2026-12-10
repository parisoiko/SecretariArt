using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.Tests.Integration;

namespace SecretariArt.Tests.Services;

// Email notifications step 2: the outbox (IEmailOutbox) and what EmailWorker runs (EmailOutboxSender). Queued in the
// caller's save; sent once, even with two workers; retried after 1 min, 5 min, 30 min, 2 h and 6 h, then failed;
// bodies cleared after 30 days. The clock starts 1 September 2026, 09:00 UTC.
public sealed class EmailOutboxTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly CapturedEmails _sent = new();
    private readonly ApplicationUser _maria;
    private readonly int _atelier;

    private const string Address = "maria@test.example";
    private const string Body = "Hello Maria,\n\nYou're no longer a student at Atelier.\n";

    public EmailOutboxTests()
    {
        _connection.Open();
        _db = NewContext();
        _db.Database.EnsureCreated();
        _maria = new ApplicationUser { EmailConfirmed = true, UserName = Address, Email = Address, FirstName = "Maria", LastName = "Test" };
        _db.Users.Add(_maria);
        _db.SaveChanges();
        var atelier = new Organization
        {
            Name = "Atelier", City = "Athens", ContactEmail = "x@test.example", Status = OrganizationStatus.Active,
            InviteCode = "ATELIER1", RequestedById = _maria.Id,
        };
        _db.Organizations.Add(atelier);
        _db.SaveChanges();
        _atelier = atelier.Id;
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private SecretariArtDbContext NewContext(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).AddInterceptors(interceptors).Options);

    private EmailOutboxSender Worker(IEmailSender? sender = null, SecretariArtDbContext? db = null, ILogger<EmailOutboxSender>? log = null) =>
        new(db ?? _db, sender ?? _sent, _clock, log ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<EmailOutboxSender>.Instance,
            TestEmail.Renderer(), TestEmail.Settings());

    private void Queue(EmailMessage? message = null)
    {
        TestEmail.Outbox(_db, _clock).Queue(message ?? new EmailMessage(Address, "You're no longer a student at Atelier", Body),
            NotificationKind.Removed, _maria.Id, _atelier);
        _db.SaveChanges();
    }

    private OutgoingEmail Row() => _db.OutgoingEmails.AsNoTracking().Single();

    // ---- Queued with the save ----

    [Fact]
    public async Task Queue_IsSavedWithTheCallersSave_AndNotBefore()
    {
        TestEmail.Outbox(_db, _clock).Queue(new EmailMessage(Address, "Subject", Body), NotificationKind.Removed, _maria.Id, _atelier);
        Assert.Empty(TestEmail.Queued(_db));

        await _db.SaveChangesAsync();

        OutgoingEmail row = Row();
        Assert.Equal((OutgoingEmailStatus.Queued, 0, NotificationKind.Removed, _atelier, _maria.Id), (row.Status, row.Attempts, row.Kind, row.OrganizationId, row.UserId));
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, row.NextAttemptAt);
    }

    [Fact]
    public async Task ASaveThatIsRolledBack_QueuesNothing_AndTheWorkerSendsNothing()
    {
        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            TestEmail.Outbox(_db, _clock).Queue(new EmailMessage(Address, "Subject", Body), NotificationKind.Removed, _maria.Id, _atelier);
            await _db.SaveChangesAsync();
            await transaction.RollbackAsync();
        }
        _db.ChangeTracker.Clear();

        Assert.Equal(new OutboxRun(0, 0, 0), await Worker().SendDueAsync());
        Assert.Empty(_db.OutgoingEmails.AsNoTracking());
        Assert.Empty(_sent.All);
    }

    // ---- Sending ----

    [Fact]
    public async Task TheWorker_SendsTheMessageAsQueued_Once()
    {
        var headers = new Dictionary<string, string> { ["List-Unsubscribe"] = "<https://x.test/u>" };
        Queue(new EmailMessage(Address, "Subject", Body)
        {
            HtmlBody = "<p>Hello</p>", FromName = "Atelier via SecretariArt", ReplyTo = "office@atelier.test", Headers = headers,
        });

        Assert.Equal(new OutboxRun(1, 0, 0), await Worker().SendDueAsync());
        Assert.Equal(new OutboxRun(0, 0, 0), await Worker().SendDueAsync());

        EmailMessage sent = Assert.Single(_sent.All);
        Assert.Equal((Address, "Subject", Body, "<p>Hello</p>", "Atelier via SecretariArt", "office@atelier.test"),
            (sent.To, sent.Subject, sent.Body, sent.HtmlBody, sent.FromName, sent.ReplyTo));
        Assert.Equal(headers, sent.Headers);
        OutgoingEmail row = Row();
        Assert.Equal((OutgoingEmailStatus.Sent, 1, (DateTime?)_clock.GetUtcNow().UtcDateTime, (Guid?)null), (row.Status, row.Attempts, row.SentAt, row.ClaimId));
    }

    [Fact]
    public async Task AFailedSend_IsTriedAgainAfterEachWait_ThenMarkedFailed()
    {
        Queue();
        var failing = new ThrowingEmailSender();

        Assert.Equal(new OutboxRun(0, 1, 0), await Worker(failing).SendDueAsync());
        foreach (TimeSpan wait in EmailOutboxSender.RetryAfter)
        {
            // Not a moment before its time.
            _clock.Advance(wait - TimeSpan.FromSeconds(1));
            await Worker(failing).SendDueAsync();
            Assert.Equal(OutgoingEmailStatus.Queued, Row().Status);
            _clock.Advance(TimeSpan.FromSeconds(1));
            await Worker(failing).SendDueAsync();
        }

        OutgoingEmail row = Row();
        Assert.Equal(6, EmailOutboxSender.MaxAttempts);
        Assert.Equal((OutgoingEmailStatus.Failed, 6, 6), (row.Status, row.Attempts, failing.Attempts));
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, row.FailedAt);
        // Given up: never tried again.
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(new OutboxRun(0, 0, 0), await Worker(failing).SendDueAsync());
        Assert.Equal(6, failing.Attempts);
    }

    [Fact]
    public async Task ASendThatWorksOnTheSecondTry_IsSentOnce()
    {
        Queue();
        await Worker(new ThrowingEmailSender()).SendDueAsync();
        _clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(new OutboxRun(1, 0, 0), await Worker().SendDueAsync());

        Assert.Single(_sent.All);
        Assert.Equal((OutgoingEmailStatus.Sent, 2), (Row().Status, Row().Attempts));
    }

    // The log says which row and kind failed, never the address or the text.
    [Fact]
    public async Task AFailedSend_IsLoggedWithoutTheAddressOrBody()
    {
        Queue();
        var log = new ListLogger();

        await Worker(new ThrowingEmailSender(), log: log).SendDueAsync();

        string logged = Assert.Single(log.Lines);
        Assert.Contains("Removed", logged);
        Assert.DoesNotContain("maria", logged, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("no longer", logged);
    }

    // ---- Two workers (two app instances) ----

    // The second worker runs whole between the first one's look for due rows and its claim: the claim requires the
    // row still to be due, so the first takes nothing. Without that condition in the claim, the email went twice.
    [Fact]
    public async Task TwoWorkersAtOnce_TheOneThatClaimsSecond_SendsNothing()
    {
        Queue();
        await using SecretariArtDbContext otherDb = NewContext();
        await using SecretariArtDbContext slowerDb = NewContext(new RaceBeforeCommand("\"ClaimId\"", async (DbCommand _) =>
            Assert.Equal(new OutboxRun(1, 0, 0), await Worker(db: otherDb).SendDueAsync())));

        OutboxRun slower = await Worker(db: slowerDb).SendDueAsync();

        Assert.Equal(new OutboxRun(0, 0, 0), slower);
        Assert.Single(_sent.All);
        Assert.Equal((OutgoingEmailStatus.Sent, 1), (Row().Status, Row().Attempts));
    }

    // The other worker runs while the first is in the middle of sending: the row is claimed (not due until the claim
    // runs out), so it isn't taken.
    [Fact]
    public async Task AWorkerRunningDuringAnothersSend_LeavesTheClaimedRow()
    {
        Queue();
        await using SecretariArtDbContext otherDb = NewContext();
        OutboxRun? during = null;
        var sender = new CallbackSender(_sent, async () => during = await Worker(db: otherDb).SendDueAsync());

        Assert.Equal(new OutboxRun(1, 0, 0), await Worker(sender).SendDueAsync());

        Assert.Equal(new OutboxRun(0, 0, 0), during);
        Assert.Single(_sent.All);
    }

    // A slow SMTP server: the first send takes longer than a claim lasts. Each row is claimed just before its own
    // send, so the second row's claim is fresh while it is being sent, and another worker running then takes nothing.
    // (Claiming both at the start, the second's claim had run out and the other worker sent it again.)
    [Fact]
    public async Task ASlowSendLongerThanAClaim_NeverLetsAnotherWorkerSendTheNextRowToo()
    {
        Queue(new EmailMessage("first@test.example", "First", Body));
        Queue(new EmailMessage("second@test.example", "Second", Body));
        await using SecretariArtDbContext otherDb = NewContext();
        int sends = 0;
        var sender = new CallbackSender(_sent, async () =>
        {
            if (++sends == 1)
            {
                _clock.Advance(EmailOutboxSender.ClaimLasts + TimeSpan.FromMinutes(1));
            }
            else
            {
                Assert.Equal(new OutboxRun(0, 0, 0), await Worker(db: otherDb).SendDueAsync());
            }
        });

        Assert.Equal(new OutboxRun(2, 0, 0), await Worker(sender).SendDueAsync());

        Assert.Single(_sent.To("first@test.example"));
        Assert.Single(_sent.To("second@test.example"));
        Assert.All(_db.OutgoingEmails.AsNoTracking().ToList(), e => Assert.Equal((OutgoingEmailStatus.Sent, 1), (e.Status, e.Attempts)));
    }

    // The app stopping during a send: that send is recorded, and the next row is never claimed (no try spent on it,
    // nothing left claimed).
    [Fact]
    public async Task StoppingDuringARun_LeavesTheRestQueuedWithNoTrySpent()
    {
        Queue(new EmailMessage("first@test.example", "First", Body));
        Queue(new EmailMessage("second@test.example", "Second", Body));
        using var stopping = new CancellationTokenSource();
        var sender = new CallbackSender(_sent, () => { stopping.Cancel(); return Task.CompletedTask; });

        Assert.Equal(new OutboxRun(1, 0, 0), await Worker(sender).SendDueAsync(stopping.Token));

        var rows = _db.OutgoingEmails.AsNoTracking().OrderBy(e => e.Id).ToList();
        Assert.Equal((OutgoingEmailStatus.Sent, 1), (rows[0].Status, rows[0].Attempts));
        Assert.Equal((OutgoingEmailStatus.Queued, 0, (Guid?)null), (rows[1].Status, rows[1].Attempts, rows[1].ClaimId));
    }

    // A worker that stopped mid-send (a crash, a restart) leaves the row claimed: once the claim runs out, another
    // worker sends it; the stopped worker's claim can no longer record anything.
    [Fact]
    public async Task ARowLeftClaimedByAStoppedWorker_IsSentAfterTheClaimRunsOut()
    {
        Queue();
        Guid stale = Guid.NewGuid();
        await _db.OutgoingEmails.ExecuteUpdateAsync(set => set
            .SetProperty(e => e.Status, OutgoingEmailStatus.Sending).SetProperty(e => e.ClaimId, stale).SetProperty(e => e.Attempts, 1)
            .SetProperty(e => e.NextAttemptAt, _clock.GetUtcNow().UtcDateTime + EmailOutboxSender.ClaimLasts));

        _clock.Advance(EmailOutboxSender.ClaimLasts - TimeSpan.FromSeconds(1));
        Assert.Equal(new OutboxRun(0, 0, 0), await Worker().SendDueAsync());
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(new OutboxRun(1, 0, 0), await Worker().SendDueAsync());

        OutgoingEmail row = Row();
        Assert.Equal((OutgoingEmailStatus.Sent, 2), (row.Status, row.Attempts));
        Assert.Single(_sent.All);
    }

    // A worker stopped during the last try: given up, not sent a seventh time.
    [Fact]
    public async Task ARowLeftClaimedOnItsLastTry_IsMarkedFailed()
    {
        Queue();
        await _db.OutgoingEmails.ExecuteUpdateAsync(set => set
            .SetProperty(e => e.Status, OutgoingEmailStatus.Sending).SetProperty(e => e.ClaimId, Guid.NewGuid())
            .SetProperty(e => e.Attempts, EmailOutboxSender.MaxAttempts));
        _clock.Advance(EmailOutboxSender.ClaimLasts);

        Assert.Equal(new OutboxRun(0, 0, 1), await Worker().SendDueAsync());

        Assert.Equal(OutgoingEmailStatus.Failed, Row().Status);
        Assert.Empty(_sent.All);
    }

    // ---- Clearing old bodies ----

    [Fact]
    public async Task Bodies_AreClearedThirtyDaysAfterSendingOrFailing_TheRowStays()
    {
        Queue(new EmailMessage(Address, "Sent", Body) { HtmlBody = "<p>Hi</p>", Headers = new Dictionary<string, string> { ["List-Unsubscribe"] = "<https://x.test/emails/turn-off/one-click?token=secret>" } });
        await Worker().SendDueAsync();
        Queue(new EmailMessage(Address, "Failed", Body));
        await _db.OutgoingEmails.Where(e => e.Subject == "Failed").ExecuteUpdateAsync(set => set
            .SetProperty(e => e.Status, OutgoingEmailStatus.Failed).SetProperty(e => e.FailedAt, _clock.GetUtcNow().UtcDateTime));
        _clock.Advance(TimeSpan.FromDays(29));
        // Waiting to be sent: never cleared, however old.
        Queue(new EmailMessage(Address, "Waiting", Body));
        await _db.OutgoingEmails.Where(e => e.Subject == "Waiting").ExecuteUpdateAsync(set => set
            .SetProperty(e => e.NextAttemptAt, _clock.GetUtcNow().UtcDateTime.AddYears(1)));

        Assert.Equal(0, await Worker().ClearOldBodiesAsync());
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(2, await Worker().ClearOldBodiesAsync());
        Assert.Equal(0, await Worker().ClearOldBodiesAsync());

        var rows = _db.OutgoingEmails.AsNoTracking().OrderBy(e => e.Id).ToList();
        foreach (OutgoingEmail cleared in rows.Take(2))
        {
            Assert.Equal(("", "", null, null, null), (cleared.To, cleared.Subject, cleared.Body, cleared.HtmlBody, cleared.Headers));
            Assert.Equal(_clock.GetUtcNow().UtcDateTime, cleared.BodyClearedAt);
            // Who, which school, what kind and when stay.
            Assert.Equal((_maria.Id, (int?)_atelier, NotificationKind.Removed), (cleared.UserId, cleared.OrganizationId, cleared.Kind));
            Assert.NotEqual(default, cleared.CreatedAt);
        }
        Assert.Equal((Address, "Waiting", Body), (rows[2].To, rows[2].Subject, rows[2].Body));
    }

    // ---- Helpers ----

    // Sends through `inner`, running `during` first, as if another worker ran while this one was sending.
    private sealed class CallbackSender(IEmailSender inner, Func<Task> during) : IEmailSender
    {
        public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            await during();
            await inner.SendAsync(message, cancellationToken);
        }
    }

    // Keeps every log line, with its exception's message.
    private sealed class ListLogger : ILogger<EmailOutboxSender>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception) + " " + exception?.Message);
    }
}
