using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace SecretariArt.Extensions;

// How many requests each kind of action allows, per window. Read from the "RateLimits" section, so a deployment (or
// the tests) can change them without code. Each limit is per signed-in person, or per IP address for visitors.
public class RateLimitSettings
{
    // Every request, as a flood guard: far above what a person clicking through the site does.
    public RateLimit Global { get; set; } = new(600, 60);

    // Password guessing. Identity also locks an account after 5 wrong passwords; this limits trying many accounts
    // from one address. Generous enough for a school whose students share one address.
    public RateLimit SignIn { get; set; } = new(30, 60);

    // Fake accounts. A class registering together from one school network still fits.
    public RateLimit Register { get; set; } = new(20, 600);

    // Guessing invite codes to discover organisations (the join form and /join/{code} links).
    public RateLimit InviteCodes { get; set; } = new(10, 600);

    // Spam organisation requests to the platform admins.
    public RateLimit OrganizationRequests { get; set; } = new(5, 3600);

    // Generating a timetable takes seconds of CPU: enough tries for real work, not for keeping the server busy.
    public RateLimit Generation { get; set; } = new(10, 600);

    // "Forgot password" and reset forms: flooding someone's inbox, or guessing reset links.
    public RateLimit AccountRecovery { get; set; } = new(10, 600);

    // Removing people from an organisation (B6): a script, or a stolen admin session, emptying a school in seconds.
    // Generous enough for an office taking off, one by one, a class that has left.
    public RateLimit MemberChanges { get; set; } = new(30, 600);

    // Changes that notify and email other people (email notifications step 4): moving, adding or removing classes,
    // using a draft, changing a group's teacher, deleting a course or group, enrolment changes that cancel check-ins,
    // and the payment forms. Each post can email a whole group, so a script, a stuck key or a stolen admin session
    // could flood a school's families. 60 posts a minute is about one a second, well beyond an office recording a
    // stack of payments or rearranging a timetable by hand (each form takes several seconds to fill in), yet it caps
    // a script at a minute's worth of posts.
    public RateLimit NotifyingChanges { get; set; } = new(60, 60);

    // Turning emails off from an email's link (email notifications step 5): the turn-off page's button and the one-click
    // address mail programs post to, neither signed in, so counted per address. A token can't be guessed (it's
    // signed), so this only keeps a script from keeping the database busy. Generous, because one-click posts come from
    // the mail provider's servers: many families on one provider share its few addresses.
    public RateLimit TurnOffEmails { get; set; } = new(60, 60);

    // The language switch at the top of every page (Greek milestone), signed in or out. It changes only the person's own
    // setting, but each post signed in writes to the database: far above anyone clicking it, a cap on a script.
    public RateLimit ChangeLanguage { get; set; } = new(30, 60);

    // Calendar milestone, step 2: a calendar app reading someone's subscription link (/calendar/{token}.ics). Unlike the
    // limits above, it counts reads (the link is only ever read), and it isn't a policy: CalendarFeedLimits counts it
    // in the endpoint, per link (its owner), once the link is known to be real. Not per address: Google and Apple fetch
    // from a few shared servers, so a limit per address would let one busy provider lock everyone else out. Far above
    // any calendar app's refresh (Google every 8 to 24 hours, Apple and Outlook every few minutes at most).
    public RateLimit CalendarFeed { get; set; } = new(60, 3600);

    // Fetches with a token that isn't anyone's (made up, or a link made new or turned off), per address: guessing is
    // pointless against 256 bits, and this keeps a script from keeping the database busy trying. An address over it
    // gets no look-up at all until the window frees up, its real links included.
    public RateLimit CalendarFeedUnknown { get; set; } = new(30, 60);

    // "Make a subscription link", "Make a new link" and "Turn off" on My schedule, per person: each writes a row, and a
    // new link breaks the old one in every calendar. Far above anyone pressing them, a cap on a script.
    public RateLimit CalendarLink { get; set; } = new(10, 600);
}

// A plain class (not a positional record), so configuration can override one value and keep the other.
public class RateLimit
{
    public RateLimit() { }

    public RateLimit(int permitLimit, int windowSeconds) => (PermitLimit, WindowSeconds) = (permitLimit, windowSeconds);

    public int PermitLimit { get; set; }
    public int WindowSeconds { get; set; }
}

public static class RateLimitPolicies
{
    public const string SignIn = "sign-in";
    public const string Register = "register";
    public const string InviteCodes = "invite-codes";
    public const string OrganizationRequests = "organization-requests";
    public const string Generation = "generation";
    public const string AccountRecovery = "account-recovery";
    public const string MemberChanges = "member-changes";
    public const string NotifyingChanges = "notifying-changes";
    public const string TurnOffEmails = "turn-off-emails";
    public const string ChangeLanguage = "change-language";
    public const string CalendarLink = "calendar-link";

    // Where the "too many requests" page reads how long to wait.
    public const string RetryAfterItem = "RetryAfterSeconds";
    private const string SegmentItem = "RateLimitSegmentSeconds";

    public static IServiceCollection AddSecretariArtRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RateLimitSettings>(configuration.GetSection("RateLimits"));
        services.AddSingleton<CalendarFeedLimits>();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // Everything except the error pages (the "too many requests" page itself must always be reachable) and the
            // calendar feed endpoint itself (GET/HEAD /calendar/{token}.ics, marked CalendarFeedEndpoints.FeedEndpoint):
            // calendar apps fetch it from a few shared servers (Google's, Apple's), so a flood guard per address would
            // let one busy provider lock out everyone's calendar. It has bounded limits of its own instead
            // (CalendarFeedLimits: per link, and per address for tokens that are no one's).
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.Request.Path.StartsWithSegments("/error")
                    ? RateLimitPartition.GetNoLimiter("error-pages")
                    : context.GetEndpoint()?.Metadata.GetMetadata<CalendarFeedEndpoints.FeedEndpoint>() != null
                        ? RateLimitPartition.GetNoLimiter("calendar-links")
                        : Window(context, s => s.Global, "global"));

            options.AddPolicy(SignIn, context => Action(context, s => s.SignIn, SignIn, byAddress: true));
            options.AddPolicy(Register, context => Action(context, s => s.Register, Register, byAddress: true));
            // Every look-up counts here, GETs included: /join/{code} links are how codes would be guessed. Opening the
            // empty Join page (/join, the same Blazor page that takes the form's post) looks nothing up.
            options.AddPolicy(InviteCodes, context =>
                IsReading(context) && !context.Request.RouteValues.ContainsKey("code")
                    ? RateLimitPartition.GetNoLimiter($"{InviteCodes}:reading")
                    : Window(context, s => s.InviteCodes, InviteCodes));
            options.AddPolicy(OrganizationRequests, context => Action(context, s => s.OrganizationRequests, OrganizationRequests));
            options.AddPolicy(Generation, context => Action(context, s => s.Generation, Generation));
            options.AddPolicy(AccountRecovery, context => Action(context, s => s.AccountRecovery, AccountRecovery, byAddress: true));
            options.AddPolicy(MemberChanges, context => Action(context, s => s.MemberChanges, MemberChanges));
            options.AddPolicy(NotifyingChanges, context => Action(context, s => s.NotifyingChanges, NotifyingChanges));
            options.AddPolicy(TurnOffEmails, context => Action(context, s => s.TurnOffEmails, TurnOffEmails, byAddress: true));
            options.AddPolicy(ChangeLanguage, context => Action(context, s => s.ChangeLanguage, ChangeLanguage));
            options.AddPolicy(CalendarLink, context => Action(context, s => s.CalendarLink, CalendarLink));

            options.OnRejected = (context, _) =>
            {
                HttpContext http = context.HttpContext;
                Refused(http, context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter)
                    ? (int)Math.Ceiling(retryAfter.TotalSeconds)
                    : http.Items[SegmentItem] as int?);
                return ValueTask.CompletedTask;
            };
        });
        return services;
    }

    // A refused request: how long to wait (the header, and the "too many requests" page), and one log line. The path
    // of a calendar link holds its token, the only thing protecting someone's timetable, so it's cut out: logs are read
    // by more people, and kept longer, than the link should be (calendar milestone, step 2).
    public static void Refused(HttpContext http, int? seconds)
    {
        if (seconds > 0)
        {
            http.Response.Headers.RetryAfter = seconds.ToString();
            http.Items[RetryAfterItem] = seconds;
        }
        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("SecretariArt.RateLimiting")
            .LogWarning("Rate limit hit on {Path} by {Partition}.", LoggablePath(http.Request.Path), PartitionKey(http, byAddress: false));
    }

    public static string LoggablePath(PathString path) =>
        path.StartsWithSegments(Services.CalendarFeedService.PathPrefix) ? $"{Services.CalendarFeedService.PathPrefix}/…" : path.ToString();

    // A sliding window (four segments), so a burst at the edge of one window can't double the limit. Sign-in and
    // registration are counted per address even when someone is signed in: they are what an attacker scripts.
    // Most named limits count what someone can script: posting a form. On a Blazor page the attribute covers the page's
    // GET too (one endpoint serves both), and opening the page must not use up the attempts.
    private static RateLimitPartition<string> Action(HttpContext context, Func<RateLimitSettings, RateLimit> pick, string policy, bool byAddress = false) =>
        IsReading(context)
            ? RateLimitPartition.GetNoLimiter($"{policy}:reading")
            : Window(context, pick, policy, byAddress);

    private static bool IsReading(HttpContext context) =>
        HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method);

    private static RateLimitPartition<string> Window(HttpContext context, Func<RateLimitSettings, RateLimit> pick, string policy, bool byAddress = false)
    {
        RateLimit limit = pick(context.RequestServices.GetRequiredService<IOptionsMonitor<RateLimitSettings>>().CurrentValue);
        // A sliding window frees permits one segment at a time: the longest wait if this one refuses.
        context.Items[SegmentItem] = (int)Math.Ceiling(limit.WindowSeconds / 4.0);
        return RateLimitPartition.GetSlidingWindowLimiter($"{policy}:{PartitionKey(context, byAddress)}", _ => SlidingWindow(limit));
    }

    public static SlidingWindowRateLimiterOptions SlidingWindow(RateLimit limit) => new()
    {
        PermitLimit = limit.PermitLimit,
        Window = TimeSpan.FromSeconds(limit.WindowSeconds),
        SegmentsPerWindow = 4,
        QueueLimit = 0,
    };

    // Behind a reverse proxy, RemoteIpAddress is the proxy's: configure forwarded headers there (see CLAUDE.md).
    private static string PartitionKey(HttpContext context, bool byAddress) =>
        !byAddress && context.User.FindFirstValue(ClaimTypes.NameIdentifier) is string userId
            ? $"user:{userId}"
            : $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
}

// Calendar milestone, step 2: the limits on /calendar/{token}.ics, counted by the endpoint itself. They can't be rate
// limiter policies: a policy decides before the endpoint runs, without awaiting, and whether a token is someone's
// needs the database. So, in this order:
//   1. an address with no permits left for unknown tokens is refused before any look-up (AddressHasRoom);
//   2. a token that is no one's (or not shaped like one) counts against its address (CountUnknown);
//   3. a real link counts against itself, keyed by its owner (CountLink).
// Only real links ever get a counter of their own, so a script sending made-up tokens can't fill memory with them,
// and a real link is never counted as unknown.
public sealed class CalendarFeedLimits : IDisposable
{
    private readonly IOptionsMonitor<RateLimitSettings> _settings;
    private readonly PartitionedRateLimiter<string> _unknown;
    private readonly PartitionedRateLimiter<string> _links;
    private int _linkCounters;

    public CalendarFeedLimits(IOptionsMonitor<RateLimitSettings> settings)
    {
        _settings = settings;
        _unknown = PartitionedRateLimiter.Create<string, string>(address =>
            RateLimitPartition.GetSlidingWindowLimiter(address, _ => RateLimitPolicies.SlidingWindow(settings.CurrentValue.CalendarFeedUnknown)));
        _links = PartitionedRateLimiter.Create<string, string>(owner =>
            RateLimitPartition.GetSlidingWindowLimiter(owner, _ =>
            {
                Interlocked.Increment(ref _linkCounters);
                return RateLimitPolicies.SlidingWindow(settings.CurrentValue.CalendarFeed);
            }));
    }

    // How many per-link counters were ever made (tests: made-up tokens make none).
    public int LinkCountersMade => Volatile.Read(ref _linkCounters);

    // Whether this address may still try a token that could be no one's. Takes nothing (a request for 0 permits asks
    // only whether any are left); refuses (Retry-After, the log line) when none are.
    public bool AddressHasRoom(HttpContext http) => Try(http, _unknown, Address(http), 0, _settings.CurrentValue.CalendarFeedUnknown);

    public bool CountUnknown(HttpContext http) => Try(http, _unknown, Address(http), 1, _settings.CurrentValue.CalendarFeedUnknown);

    public bool CountLink(HttpContext http, string ownerId) => Try(http, _links, ownerId, 1, _settings.CurrentValue.CalendarFeed);

    private static string Address(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static bool Try(HttpContext http, PartitionedRateLimiter<string> limiter, string key, int permits, RateLimit limit)
    {
        using RateLimitLease lease = limiter.AttemptAcquire(key, permits);
        if (lease.IsAcquired)
        {
            return true;
        }
        RateLimitPolicies.Refused(http, lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter)
            ? (int)Math.Ceiling(retryAfter.TotalSeconds)
            : (int)Math.Ceiling(limit.WindowSeconds / 4.0));
        return false;
    }

    public void Dispose()
    {
        _unknown.Dispose();
        _links.Dispose();
    }
}
