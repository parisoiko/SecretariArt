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

    // Where the "too many requests" page reads how long to wait.
    public const string RetryAfterItem = "RetryAfterSeconds";
    private const string SegmentItem = "RateLimitSegmentSeconds";

    public static IServiceCollection AddSecretariArtRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RateLimitSettings>(configuration.GetSection("RateLimits"));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // Everything except the error pages: the "too many requests" page itself must always be reachable.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.Request.Path.StartsWithSegments("/error")
                    ? RateLimitPartition.GetNoLimiter("error-pages")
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

            options.OnRejected = (context, _) =>
            {
                HttpContext http = context.HttpContext;
                int? seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter)
                    ? (int)Math.Ceiling(retryAfter.TotalSeconds)
                    : http.Items[SegmentItem] as int?;
                if (seconds > 0)
                {
                    http.Response.Headers.RetryAfter = seconds.ToString();
                    http.Items[RetryAfterItem] = seconds;
                }
                http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("SecretariArt.RateLimiting")
                    .LogWarning("Rate limit hit on {Path} by {Partition}.", http.Request.Path, PartitionKey(http, byAddress: false));
                return ValueTask.CompletedTask;
            };
        });
        return services;
    }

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
        return RateLimitPartition.GetSlidingWindowLimiter($"{policy}:{PartitionKey(context, byAddress)}", _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = limit.PermitLimit,
            Window = TimeSpan.FromSeconds(limit.WindowSeconds),
            SegmentsPerWindow = 4,
            QueueLimit = 0,
        });
    }

    // Behind a reverse proxy, RemoteIpAddress is the proxy's: configure forwarded headers there (see CLAUDE.md).
    private static string PartitionKey(HttpContext context, bool byAddress) =>
        !byAddress && context.User.FindFirstValue(ClaimTypes.NameIdentifier) is string userId
            ? $"user:{userId}"
            : $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
}
