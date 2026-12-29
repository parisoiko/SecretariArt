using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SecretariArt.Data;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

// The whole app in memory, on an in-memory SQLite database instead of SQL Server. Development environment,
// so the platform admin and the demo organisations are seeded (see DbInitializer).
public class SecretariArtFactory : WebApplicationFactory<Program>
{
    protected virtual IEnumerable<(string Limit, int Permits)> Limits =>
        new[] { "Global", "SignIn", "Register", "InviteCodes", "OrganizationRequests", "Generation", "AccountRecovery", "MemberChanges", "NotifyingChanges", "TurnOffEmails", "ChangeLanguage", "CalendarFeed", "CalendarFeedUnknown", "CalendarLink" }.Select(l => (l, 100_000));

    // An in-memory SQLite database lives as long as one connection to it stays open.
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public SecretariArtFactory() => _connection.Open();

    // How many tables the in-memory database has (StartupSettingsTests: a refused start creates none).
    public long TableCount()
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table'";
        return (long)command.ExecuteScalar()!;
    }

    // Development: the demo data the tests read is seeded. StartupSettingsTests starts the app as in production.
    protected virtual string Environment => "Development";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environment);
        // Billing runs when pages ask for it; the hourly worker would share the one SQLite connection at random times.
        builder.UseSetting("Billing:RunInBackground", "false");
        // The same for the email worker: tests send what the outbox holds themselves (SendQueuedEmailsAsync).
        builder.UseSetting("Email:RunInBackground", "false");
        // And the nightly clean-up of never-confirmed accounts: AccountCleanupTests run it themselves on a ManualClock.
        builder.UseSetting("Accounts:CleanUpInBackground", "false");
        // Every test comes from the same in-memory address and signs in many times: limits high enough never to
        // get in the way (RateLimitTests checks them with low ones).
        foreach ((string limit, int permits) in Limits)
        {
            builder.UseSetting($"RateLimits:{limit}:PermitLimit", permits.ToString());
        }
        builder.ConfigureServices(services =>
        {
            // Since EF Core 8 the provider is configured through IDbContextOptionsConfiguration<T>: remove it too,
            // or SQL Server would still be configured next to SQLite.
            services.RemoveAll<DbContextOptions<SecretariArtDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<SecretariArtDbContext>>();
            services.AddDbContext<SecretariArtDbContext>(options => options.UseSqlite(_connection));
            // Emails are kept here for the tests to read, instead of written to App_Data (SmtpDeliveryTests keep the
            // configured sender).
            if (CaptureEmails)
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(Emails);
            }
        });
    }

    public CapturedEmails Emails { get; } = new();

    // What the email worker does every minute: sends the queued emails (to Emails, when captured).
    public async Task<OutboxRun> SendQueuedEmailsAsync()
    {
        using IServiceScope scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<EmailOutboxSender>().SendDueAsync();
    }

    protected virtual bool CaptureEmails => true;

    // Whether Emails holds what the app sends (false: SMTP, or a sender a test put in place).
    public bool CapturesEmails => CaptureEmails;

    public HttpClient CreateBrowser(bool followRedirects = true)
    {
        HttpClient browser = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = followRedirects });
        // RegisterNewUserAsync needs the app behind the browser, to read the confirmation email.
        BrowserExtensions.Apps.AddOrUpdate(browser, this);
        return browser;
    }

    // Step 9: account emails (password reset, confirmation, "you already have an account") leave after the page has
    // answered, from an in-memory queue. Waits until the queue has sent everything (or given up on it).
    public async Task AccountEmailsSentAsync()
    {
        var queue = Services.GetRequiredService<AccountEmailQueue>();
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (queue.Pending > 0)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "The account email queue didn't empty in 20 seconds.");
            await Task.Delay(10);
        }
    }

    // A confirmation link for the account with this address, as its email would carry it (for apps whose emails the
    // tests can't read: SMTP, a failing sender).
    public async Task<string> ConfirmationLinkAsync(string email)
    {
        using IServiceScope scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Models.ApplicationUser>>();
        Models.ApplicationUser user = (await users.FindByEmailAsync(email))!;
        string token = await users.GenerateEmailConfirmationTokenAsync(user);
        return $"/account/confirm-email?userId={Uri.EscapeDataString(user.Id)}&code={PasswordResetService.EncodeCode(token)}";
    }

    // "Now" as the app sees it (its TimeProvider): a test that compares with times the app stamps reads this, not
    // DateTime.UtcNow, so it holds with a factory that moves the clock.
    public DateTime UtcNow => Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;

    public T Query<T>(Func<SecretariArtDbContext, T> query)
    {
        using IServiceScope scope = Services.CreateScope();
        return query(scope.ServiceProvider.GetRequiredService<SecretariArtDbContext>());
    }

    // Sets an account's language, as the switch saves it: for a test about what someone receives (their notices and
    // emails are worded in it) rather than what they read signed in (SignInReadingAsync).
    public void SetLanguage(string email, string? language) =>
        Query(db => db.Users.Where(u => u.Email == email).ExecuteUpdate(set => set.SetProperty(u => u.Language, language)));

    // Puts every account's language back as it was when disposed: a test that pins a demo person's language on the
    // shared database (SignInReadingAsync saves it on the account) leaves them as seeded for the tests after it.
    public IDisposable KeepingLanguages()
    {
        List<(string Id, string? Language)> saved = Query(db => db.Users.Select(u => new ValueTuple<string, string?>(u.Id, u.Language)).ToList());
        return new Restore(() =>
        {
            foreach (var language in saved.GroupBy(u => u.Language))
            {
                string[] ids = language.Select(u => u.Id).ToArray();
                Query(db => db.Users.Where(u => ids.Contains(u.Id)).ExecuteUpdate(set => set.SetProperty(u => u.Language, language.Key)));
            }
        });
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }
}

// One app and one database for all integration tests: tests use their own new users, so they don't interfere.
[CollectionDefinition(Name)]
public class IntegrationTests : ICollectionFixture<SecretariArtFactory>
{
    public const string Name = "Integration tests";
}

public static class BrowserExtensions
{
    private const string TokenField = "__RequestVerificationToken";
    private const string HandlerField = "_handler";
    private static readonly Regex Forms = new(@"<form\b([^>]*)>(.*?)</form>", RegexOptions.Singleline);
    private static readonly Regex Inputs = new(@"<input\b[^>]*>");
    private static readonly Regex Attribute = new("""\b(name|value|action)="([^"]*)" """.TrimEnd());

    // Like a person filling in a form: load the page, find the form being submitted, then post its hidden fields
    // (anti-forgery token, and for a Blazor form its name, "_handler") with the given fields.
    // The form is the one named by a "_handler" field, if given (several Blazor forms post to the same page), or else
    // the one whose action is postUrl. A page with neither falls back to its first token.
    public static Task<HttpResponseMessage> SubmitFormAsync(
        this HttpClient client, string pageUrl, string postUrl, Dictionary<string, string> fields) =>
        client.SubmitFormPairsAsync(pageUrl, postUrl, fields);

    // The same, for a form that sends one name several times (a list of checkboxes: Input.Features=Piano&Input.Features=Mirrors).
    public static async Task<HttpResponseMessage> SubmitFormPairsAsync(
        this HttpClient client, string pageUrl, string postUrl, IEnumerable<KeyValuePair<string, string>> fields)
    {
        string page = await client.GetStringAsync(pageUrl);
        string postPath = PathOf(postUrl);
        var forms = Forms.Matches(page)
            .Select(m => (Action: Attr(m.Groups[1].Value, "action"), Hidden: HiddenFields(m.Groups[2].Value)))
            .Where(f => f.Hidden.ContainsKey(TokenField))  // only POST forms carry one; GET forms (filters) can share an action
            .ToList();
        List<KeyValuePair<string, string>> form = fields.ToList();
        string? handler = form.FirstOrDefault(f => f.Key == HandlerField).Value;
        var chosen = handler != null
            ? forms.FirstOrDefault(f => f.Hidden.GetValueOrDefault(HandlerField) == handler)
            : forms.FirstOrDefault(f => PathOf(f.Action ?? pageUrl) == postPath);

        Dictionary<string, string> hidden = chosen.Hidden
            ?? HiddenFields(page).Where(h => h.Key == TokenField).ToDictionary();
        Assert.True(hidden.ContainsKey(TokenField), $"No anti-forgery token for {postUrl} on {pageUrl}.");

        foreach (string name in new[] { TokenField, HandlerField })
        {
            if (hidden.TryGetValue(name, out string? value) && form.All(f => f.Key != name))
            {
                form.Add(new(name, value));
            }
        }
        return await client.PostAsync(postUrl, new FormUrlEncodedContent(form));
    }

    // The anti-forgery token and Blazor's form name among a form's inputs (attributes in any order).
    private static Dictionary<string, string> HiddenFields(string html) =>
        Inputs.Matches(html)
            .Select(m => (Name: Attr(m.Value, "name"), Value: Attr(m.Value, "value")))
            .Where(i => i.Name is TokenField or HandlerField && i.Value != null)
            .DistinctBy(i => i.Name)
            .ToDictionary(i => i.Name!, i => i.Value!);

    private static string? Attr(string tag, string name) =>
        Attribute.Matches(tag).FirstOrDefault(m => m.Groups[1].Value == name) is { } m ? WebUtility.HtmlDecode(m.Groups[2].Value) : null;

    // "/account/login?returnUrl=…" → "/account/login"; Blazor's relative actions ("account/logout") are site-relative.
    private static string PathOf(string url)
    {
        string path = url.Split('?', '#')[0];
        return path.StartsWith('/') ? path : "/" + path;
    }

    public static Task<HttpResponseMessage> SignInAsync(this HttpClient client, string email, string password = DbInitializer.DemoPassword) =>
        client.SubmitFormAsync("/account/login", "/account/login", new() { ["Input.Email"] = email, ["Input.Password"] = password });

    // Signs in reading a given language: the switch pressed on Sign in first (signed out), which wins at sign-in and
    // is saved on the account, as a person would do it. Since Greek step 8 the demo people have a language of their
    // own (Dimitra and Giorgos Greek, Eleni and Nikos English, plan default 11), which signing in brings back: a test
    // that reads a demo person's pages in one language pins it rather than relying on the seed or on test order.
    public static async Task<HttpResponseMessage> SignInReadingAsync(this HttpClient client, string email, string language, string password = DbInitializer.DemoPassword)
    {
        HttpResponseMessage switched = await client.SubmitFormAsync("/account/login", "/language",
            new() { ["language"] = language, ["returnUrl"] = "/account/login" });
        Assert.True(switched.IsSuccessStatusCode, $"The language switch answered {switched.StatusCode}.");
        return await client.SignInAsync(email, password);
    }

    // The app behind each browser (SecretariArtFactory.CreateBrowser).
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HttpClient, SecretariArtFactory> Apps = new();

    // Registers a brand-new user, confirms their address through the real confirm page with the link from their
    // confirmation email (step 9), and signs them in. Returns their email. The confirmation email is taken out of the
    // captured ones, so a test counts only the emails it is about.
    public static async Task<string> RegisterNewUserAsync(this HttpClient client, string firstName = "Anna")
    {
        Assert.True(Apps.TryGetValue(client, out SecretariArtFactory? app), "Register with a browser from SecretariArtFactory.CreateBrowser.");
        string email = $"{firstName.ToLowerInvariant()}.{Guid.NewGuid():N}@test.example";
        HttpResponseMessage response = await client.SubmitFormAsync("/account/register", "/account/register", new()
        {
            ["Input.FirstName"] = firstName,
            ["Input.LastName"] = "Tester",
            ["Input.Email"] = email,
            ["Input.PhoneNumber"] = "+30 690 000 0000",
            ["Input.Password"] = DbInitializer.DemoPassword,
            ["Input.ConfirmPassword"] = DbInitializer.DemoPassword,
        });
        // In the page's language (Greek step 2): a browser asking for Greek gets Greek.
        Assert.Matches("Check your email|Ελέγξτε το email σας", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));

        await app!.AccountEmailsSentAsync();
        string link;
        if (app.CapturesEmails)
        {
            EmailMessage confirmation = Assert.Single(app.Emails.To(email), m => m.Subject is "Confirm your email address for SecretariArt" or "Επιβεβαιώστε τη διεύθυνση email σας για το SecretariArt");
            app.Emails.Remove(confirmation);
            link = ConfirmationLink(confirmation);
        }
        else
        {
            link = await app.ConfirmationLinkAsync(email);
        }
        await client.ConfirmAsync(link);

        // A new account belongs to no organisation yet: the welcome page (in Greek with no name, as Greek greets: step 3).
        string welcome = WebUtility.HtmlDecode(await (await client.SignInAsync(email)).Content.ReadAsStringAsync());
        Assert.Contains(welcome.Contains("<html lang=\"el-GR\"") ? "Καλώς ήρθατε" : $"Welcome, {firstName}", welcome);
        return email;
    }

    // The confirm page's address in a confirmation email (path and query).
    public static string ConfirmationLink(EmailMessage message) =>
        new Uri(WebUtility.HtmlDecode(Regex.Match(message.Body, @"http\S+/account/confirm-email\S+").Value)).PathAndQuery;

    // Opens a confirmation link and presses its button, as a person would. Returns the page after the redirect.
    // formPage: where to take the anti-forgery token from when the link's own page shows no button (an expired or
    // broken link, one already used): the post is then a crafted one, with the link's fields. password: the account's,
    // which the button asks for (review, step 9).
    public static Task<HttpResponseMessage> ConfirmAsync(this HttpClient client, string link, string? formPage = null, string password = DbInitializer.DemoPassword)
    {
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri("http://localhost" + link).Query);
        return client.SubmitFormAsync(formPage ?? link, link, new()
        {
            ["_handler"] = "confirm-email",
            ["Input.UserId"] = query.GetValueOrDefault("userId").ToString(),
            ["Input.Code"] = query.GetValueOrDefault("code").ToString(),
            ["Input.ReturnUrl"] = query.GetValueOrDefault("returnUrl").ToString(),
            ["Input.Password"] = password,
        });
    }
}

public class CapturedEmails : IEmailSender
{
    private readonly List<EmailMessage> _sent = [];

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        lock (_sent) _sent.Add(message);
        return Task.CompletedTask;
    }

    public List<EmailMessage> To(string email)
    {
        lock (_sent) return _sent.Where(m => m.To == email).ToList();
    }

    public List<EmailMessage> All
    {
        get { lock (_sent) return [.. _sent]; }
    }

    public void Remove(EmailMessage message)
    {
        lock (_sent) _sent.Remove(message);
    }

    public void Clear()
    {
        lock (_sent) _sent.Clear();
    }
}
