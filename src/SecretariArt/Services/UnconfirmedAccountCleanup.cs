using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecretariArt.Data;
using SecretariArt.Models;

namespace SecretariArt.Services;

// Section "Accounts" (membership history and clean-up, step 2). UnconfirmedDays: how long an account whose address was
// never confirmed waits before it's removed (owner, Q1 A: 14). CleanUpInBackground: the nightly run at 02:00; the
// tests switch it off and call the clean-up themselves with a ManualClock.
public class AccountCleanupSettings
{
    public const string Section = "Accounts";
    public const int DefaultUnconfirmedDays = 14;

    public int UnconfirmedDays { get; set; } = DefaultUnconfirmedDays;

    public bool CleanUpInBackground { get; set; } = true;
}

// What one run did: accounts removed, and accounts that would have gone but hold something (kept, never deleted).
public record AccountCleanupResult(int Removed, int Kept);

public interface IUnconfirmedAccountCleanup
{
    Task<AccountCleanupResult> RunAsync(CancellationToken cancellationToken = default);
}

// Removes accounts nobody confirmed (owner, 28 Dec; plan docs/plans/2026-12-28-membership-history-and-cleanup.md, part
// A). An account goes only when all of these hold at the moment it's deleted:
// - its address was never confirmed (a confirmed account is never deleted, whatever else);
// - it was made more than UnconfirmedDays ago: a plain CreatedAt < cutoff, so an empty CreatedAt (a confirmed account
//   from before step 1) never matches; never "IS NULL OR …";
// - no account link was sent to it in the last LinkWindow (longer than the 24-hour confirmation link and the 2-hour
//   reset link), so someone pressing Confirm or choosing a password from a live link always finds their account;
// - it holds nothing (HoldsNothing).
// Each batch is one conditional DELETE that repeats every condition, so they're checked when deleting, not when the
// candidates were read: a link stamped (AccountEmailSender) or an address confirmed in between keeps the account. The
// database takes with it every row that cascades from an account: Identity's claims, logins, tokens and roles (a role
// keeps the account, so never in practice), memberships (likewise), notifications, outgoing emails, email preferences,
// the calendar link and teaching availability (normally none exist). The same conditions, as SQL, are the install clean-up
// in migration AccountCleanupAtInstall (AccountCleanupTests compares the two).
// Logs counts only, never an address, a name or an id.
public class UnconfirmedAccountCleanup(
    SecretariArtDbContext db, IOptions<AccountCleanupSettings> settings, TimeProvider clock, ILogger<UnconfirmedAccountCleanup> logger)
    : IUnconfirmedAccountCleanup
{
    public static readonly TimeSpan LinkWindow = TimeSpan.FromDays(2);

    // Small batches, so one run never holds locks on the accounts table for long.
    public const int BatchSize = 100;

    public async Task<AccountCleanupResult> RunAsync(CancellationToken cancellationToken = default)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime createdBefore = now - TimeSpan.FromDays(settings.Value.UnconfirmedDays);
        DateTime linkBefore = now - LinkWindow;

        int removed = 0;
        while (true)
        {
            List<string> ids = await HoldsNothing(Waiting(createdBefore, linkBefore))
                .OrderBy(u => u.CreatedAt).ThenBy(u => u.Id)
                .Select(u => u.Id).Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (ids.Count == 0)
            {
                break;
            }
            int deleted = await HoldsNothing(Waiting(createdBefore, linkBefore))
                .Where(u => ids.Contains(u.Id))
                .ExecuteDeleteAsync(cancellationToken);
            removed += deleted;
            // Fewer than read: the rest changed in between (a link sent, an address confirmed) and stay. Either way,
            // nothing more to find when the batch wasn't full. A full batch with none deleted (every one changed at
            // that moment) stops here too, rather than reading the same rows again: the next night catches up.
            if (ids.Count < BatchSize || deleted == 0)
            {
                break;
            }
        }

        // Kept: past its days but holding something, so never deleted. Counted on its own, not as "whatever is left",
        // which would also count accounts a stopped run left for the next night.
        int kept = await Waiting(createdBefore, linkBefore).CountAsync(cancellationToken)
            - await HoldsNothing(Waiting(createdBefore, linkBefore)).CountAsync(cancellationToken);
        if (removed > 0 || kept > 0)
        {
            logger.LogInformation("Removed {Removed} never-confirmed accounts; kept {Kept} holding data.", removed, kept);
        }
        return new AccountCleanupResult(removed, kept);
    }

    private IQueryable<ApplicationUser> Waiting(DateTime createdBefore, DateTime linkBefore) =>
        db.Users.Where(u => !u.EmailConfirmed
            && u.CreatedAt < createdBefore
            && (u.LastAccountLinkAt == null || u.LastAccountLinkAt < linkBefore));

    // The plan's list (part A, default 3): no membership (any status), no organisation it asked for, no Identity role
    // (the platform admin), no charge, enrolment or check-in. Plus every other row that points at an account without
    // going with it (being someone's decider or remover, a student discount, a course or group taught, a payment
    // recorded, a membership event about them or by them): none can exist for an account that never signed in, and if
    // one ever does the account is kept, rather than the delete failing on it and stopping the whole batch.
    // Membership events (history, step 3) are the one condition migration AccountCleanupAtInstall doesn't repeat: it runs
    // before their table exists, so there are none to find then.
    private IQueryable<ApplicationUser> HoldsNothing(IQueryable<ApplicationUser> users) =>
        users.Where(u =>
            !db.Memberships.Any(m => m.UserId == u.Id || m.DecidedById == u.Id || m.RemovedById == u.Id)
            && !db.MembershipEvents.Any(e => e.UserId == u.Id || e.ById == u.Id)
            && !db.Organizations.Any(o => o.RequestedById == u.Id)
            && !db.UserRoles.Any(r => r.UserId == u.Id)
            && !db.Charges.Any(c => c.StudentId == u.Id)
            && !db.Enrolments.Any(e => e.StudentId == u.Id)
            && !db.Bookings.Any(b => b.StudentId == u.Id)
            && !db.StudentDiscounts.Any(d => d.StudentId == u.Id)
            && !db.CourseTeachers.Any(t => t.TeacherId == u.Id)
            && !db.CourseGroups.Any(g => g.TeacherId == u.Id)
            && !db.Payments.Any(p => p.RecordedById == u.Id));
}

// Once a night at 02:00 Athens time (owner, Q2): removes never-confirmed accounts (UnconfirmedAccountCleanup). Waits
// for the next 02:00 with Task.Delay on the app's TimeProvider, so tests move a ManualClock instead of waiting a night.
// Why 02:00: Athens changes its clocks at 03:00 local time, so on the last Sunday of March 03:00 never happens and on
// the last Sunday of October it happens twice; 02:00 happens exactly once every night. If the app is down at 02:00,
// nothing runs at start: the next night catches up (an account kept one more day is harmless). Two instances running
// it at once is harmless too: every delete is conditional. Accounts:CleanUpInBackground=false switches it off.
public class AccountCleanupWorker(
    IServiceScopeFactory scopes, IOptions<AccountCleanupSettings> settings, TimeProvider clock, ILogger<AccountCleanupWorker> logger)
    : BackgroundService
{
    public static readonly TimeOnly At = new(2, 0);

    // The first 02:00 school time strictly after `after`.
    public static DateTimeOffset NextRun(DateTimeOffset after)
    {
        DateTime day = TimeZoneInfo.ConvertTime(after, SchoolTime.Zone).DateTime.Date;
        while (true)
        {
            DateTime candidate = day + At.ToTimeSpan();
            // 02:00 is never skipped nor doubled in Athens; checked anyway, should the zone's rules ever change.
            if (!SchoolTime.Zone.IsInvalidTime(candidate))
            {
                var utc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(candidate, SchoolTime.Zone), TimeSpan.Zero);
                if (utc > after)
                {
                    return utc;
                }
            }
            day = day.AddDays(1);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Value.CleanUpInBackground)
        {
            return;
        }

        DateTimeOffset next = NextRun(clock.GetUtcNow());
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan wait = next - clock.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, clock, stoppingToken);
            }
            try
            {
                using IServiceScope scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IUnconfirmedAccountCleanup>().RunAsync(stoppingToken);
            }
            // Anything but the app stopping, as EmailWorker: a timeout from the database is an OperationCanceledException
            // too, and must not end the worker (or, with the host's default, stop the app).
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "The clean-up of never-confirmed accounts failed; trying again next night.");
            }
            // From the 02:00 just run, so a timer that fired a moment early can't run it twice; from now if it woke
            // late (the machine slept), so missed nights aren't run one after another.
            DateTimeOffset now = clock.GetUtcNow();
            next = NextRun(next > now ? next : now);
        }
    }
}
