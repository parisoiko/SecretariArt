using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SecretariArt.Services;
using SecretariArt.Tests.Components;

namespace SecretariArt.Tests.Services;

// The nightly clean-up of never-confirmed accounts runs at 02:00 Athens time (owner, Q2), every night, whatever the
// clocks do: Athens moves them at 03:00 local time (last Sunday of March: 03:00 never happens; last Sunday of October:
// it happens twice), and 02:00 happens exactly once every night. With a ManualClock, so nights pass in a moment.
public sealed class AccountCleanupWorkerTests
{
    private static DateTimeOffset Utc(int year, int month, int day, int hour, int minute = 0) => new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    // ---- The next 02:00 ----

    // 2027: summer time starts Sunday 28 March (03:00 EET → 04:00 EEST) and ends Sunday 31 October (04:00 EEST →
    // 03:00 EET). 02:00 is UTC 00:00 in winter (+2) and UTC 23:00 the day before in summer (+3).
    [Theory]
    // An ordinary winter night, before and after 02:00 local.
    [InlineData("2027-01-15T10:00Z", "2027-01-16T00:00Z")]
    [InlineData("2027-01-15T23:59Z", "2027-01-16T00:00Z")]
    // Exactly 02:00: the next one, a day later, never the same moment again.
    [InlineData("2027-01-16T00:00Z", "2027-01-17T00:00Z")]
    // The spring change: Sunday's 02:00 is still winter time; Monday's is summer time, 23 hours later.
    [InlineData("2027-03-27T12:00Z", "2027-03-28T00:00Z")]
    [InlineData("2027-03-28T00:00Z", "2027-03-28T23:00Z")]
    // During the jump itself (03:00 local doesn't exist): Monday's 02:00.
    [InlineData("2027-03-28T01:30Z", "2027-03-28T23:00Z")]
    // The autumn change: Sunday's 02:00 is still summer time; Monday's is winter time, 25 hours later.
    [InlineData("2027-10-30T12:00Z", "2027-10-30T23:00Z")]
    [InlineData("2027-10-30T23:00Z", "2027-11-01T00:00Z")]
    // During the hour that happens twice (03:00–04:00 local, both times): Monday's 02:00.
    [InlineData("2027-10-31T00:30Z", "2027-11-01T00:00Z")]
    [InlineData("2027-10-31T01:30Z", "2027-11-01T00:00Z")]
    public void NextRun_Is0200InAthens(string after, string expected)
    {
        DateTimeOffset next = AccountCleanupWorker.NextRun(DateTimeOffset.Parse(after));

        Assert.Equal(DateTimeOffset.Parse(expected), next);
        Assert.Equal(new TimeOnly(2, 0), TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(next, SchoolTime.Zone).DateTime));
    }

    // Every night of a whole year comes out at 02:00 local, one night after the other, never two in a day, none skipped.
    [Fact]
    public void NextRun_EveryNightOfAYear_At0200_OneADay()
    {
        DateTimeOffset at = Utc(2027, 1, 1, 12);
        DateOnly? lastDay = null;
        for (int night = 0; night < 366; night++)
        {
            at = AccountCleanupWorker.NextRun(at);
            DateTime local = TimeZoneInfo.ConvertTime(at, SchoolTime.Zone).DateTime;
            Assert.Equal(new TimeOnly(2, 0), TimeOnly.FromDateTime(local));
            if (lastDay is { } last)
            {
                Assert.Equal(last.AddDays(1), DateOnly.FromDateTime(local));
            }
            lastDay = DateOnly.FromDateTime(local);
        }
    }

    // ---- The worker ----

    // Runs at each 02:00 across both changes, once a night, reading "now" from the clock it was given.
    [Fact]
    public async Task Worker_RunsAt0200EveryNight_AcrossBothClockChanges()
    {
        var clock = new ManualClock();
        clock.Advance(Utc(2027, 3, 26, 12) - clock.GetUtcNow());
        var cleanup = new CountingCleanup(clock);
        using var worker = Worker(clock, cleanup);
        await worker.StartAsync(CancellationToken.None);

        // Friday to Tuesday around the spring change.
        await NightsAsync(clock, cleanup,
            Utc(2027, 3, 27, 0), Utc(2027, 3, 28, 0), Utc(2027, 3, 28, 23), Utc(2027, 3, 29, 23));

        // The machine slept from Tuesday to Friday 29 October: on waking it runs once (not once per missed night),
        // then waits for the next 02:00 from now.
        clock.Advance(Utc(2027, 10, 29, 12) - clock.GetUtcNow());
        await WaitUntilAsync(() => cleanup.Runs.Count == 5);
        Assert.Equal(Utc(2027, 10, 29, 12), cleanup.Runs[^1]);

        // Saturday to Monday around the autumn change.
        await NightsAsync(clock, cleanup, Utc(2027, 10, 29, 23), Utc(2027, 10, 30, 23), Utc(2027, 11, 1, 0));

        await worker.StopAsync(CancellationToken.None);
    }

    // The app was down at 02:00 (started at 02:30): nothing runs at start; the next night catches up.
    [Fact]
    public async Task Worker_StartedAfter0200_WaitsForTheNextNight()
    {
        var clock = new ManualClock();
        clock.Advance(Utc(2027, 1, 15, 0, 30) - clock.GetUtcNow());
        var cleanup = new CountingCleanup(clock);
        using var worker = Worker(clock, cleanup);
        await worker.StartAsync(CancellationToken.None);

        await WaitUntilAsync(() => clock.NextDue != null);
        Assert.Equal(Utc(2027, 1, 16, 0), clock.NextDue);
        clock.Advance(TimeSpan.FromHours(23));
        Assert.Empty(cleanup.Runs);

        await NightsAsync(clock, cleanup, Utc(2027, 1, 16, 0));
        await worker.StopAsync(CancellationToken.None);
    }

    // A failed run is logged and the next night still comes: an ordinary error, and an OperationCanceledException that
    // isn't the app stopping (a database timeout), which must not end the worker either.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Worker_AFailedRun_DoesNotStopTheNextNight(bool cancelled)
    {
        var clock = new ManualClock();
        clock.Advance(Utc(2027, 1, 15, 12) - clock.GetUtcNow());
        var cleanup = new CountingCleanup(clock)
        {
            FailFirst = cancelled ? new OperationCanceledException("A database timeout.") : new InvalidOperationException("The database is down."),
        };
        using var worker = Worker(clock, cleanup);
        await worker.StartAsync(CancellationToken.None);

        await NightsAsync(clock, cleanup, Utc(2027, 1, 16, 0), Utc(2027, 1, 17, 0));
        Assert.False(worker.ExecuteTask!.IsCompleted);
        await worker.StopAsync(CancellationToken.None);
    }

    // Accounts:CleanUpInBackground=false (the tests' setting): the worker ends at once and never waits for a night.
    [Fact]
    public async Task Worker_SwitchedOff_NeverRuns()
    {
        var clock = new ManualClock();
        var cleanup = new CountingCleanup(clock);
        using var worker = Worker(clock, cleanup, new AccountCleanupSettings { CleanUpInBackground = false });
        await worker.StartAsync(CancellationToken.None);

        await WaitUntilAsync(() => worker.ExecuteTask?.IsCompleted == true);
        Assert.Null(clock.NextDue);
        clock.Advance(TimeSpan.FromDays(3));
        Assert.Empty(cleanup.Runs);
    }

    // For each expected night: the worker waits for exactly that moment, and runs when the clock gets there.
    private static async Task NightsAsync(ManualClock clock, CountingCleanup cleanup, params DateTimeOffset[] nights)
    {
        foreach (DateTimeOffset night in nights)
        {
            int before = cleanup.Runs.Count;
            await WaitUntilAsync(() => clock.NextDue == night);
            clock.Advance(night - clock.GetUtcNow());
            await WaitUntilAsync(() => cleanup.Runs.Count == before + 1);
            Assert.Equal(night, cleanup.Runs[^1]);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), "The worker didn't get there in 10 seconds.");
            await Task.Delay(5);
        }
    }

    private static AccountCleanupWorker Worker(ManualClock clock, CountingCleanup cleanup, AccountCleanupSettings? settings = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IUnconfirmedAccountCleanup>(cleanup);
        return new AccountCleanupWorker(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            Options.Create(settings ?? new AccountCleanupSettings()), clock, NullLogger<AccountCleanupWorker>.Instance);
    }

    // Notes when each run happened, by the clock.
    private sealed class CountingCleanup(TimeProvider clock) : IUnconfirmedAccountCleanup
    {
        private readonly List<DateTimeOffset> _runs = [];

        public Exception? FailFirst { get; set; }

        public IReadOnlyList<DateTimeOffset> Runs
        {
            get
            {
                lock (_runs)
                {
                    return _runs.ToList();
                }
            }
        }

        public Task<AccountCleanupResult> RunAsync(CancellationToken cancellationToken = default)
        {
            lock (_runs)
            {
                _runs.Add(clock.GetUtcNow());
                if (FailFirst != null && _runs.Count == 1)
                {
                    throw FailFirst;
                }
            }
            return Task.FromResult(new AccountCleanupResult(0, 0));
        }
    }
}
