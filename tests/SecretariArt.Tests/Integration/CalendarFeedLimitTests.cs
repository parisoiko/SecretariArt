using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SecretariArt.Extensions;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

// Calendar milestone, step 2: the subscription link's limits, each with its own tiny limit, app and database. A real
// link's reads count per link (CalendarFeed); tokens that are no one's count per address (CalendarFeedUnknown), and an
// address that has used those up gets no look-up at all; the global flood guard leaves the links alone; the card's
// buttons have a per-person limit (CalendarLink). Every refusal's log line has the token cut out. The look-ups are
// counted (CountingFeeds) to show which requests reach the database.
public class LoggedTinyLimitFactory(string limit, int permits) : TinyLimitFactory(limit, permits)
{
    public CapturedLogs Logs { get; } = new();

    public CountingFeeds.Counter Lookups { get; } = new();

    public CalendarFeedLimits FeedLimits => Services.GetRequiredService<CalendarFeedLimits>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICalendarFeedService>();
            services.AddScoped<CalendarFeedService>();
            services.AddScoped<ICalendarFeedService>(sp => new CountingFeeds(sp.GetRequiredService<CalendarFeedService>(), Lookups));
        });
    }
}

// The real service, counting how often a token is looked up.
public sealed class CountingFeeds(ICalendarFeedService inner, CountingFeeds.Counter counter) : ICalendarFeedService
{
    public sealed class Counter
    {
        private int _count;
        public int Count => Volatile.Read(ref _count);
        public void Add() => Interlocked.Increment(ref _count);
    }

    public Task<string?> OwnerAsync(string? token)
    {
        counter.Add();
        return inner.OwnerAsync(token);
    }

    public Task<string?> TokenAsync(string userId) => inner.TokenAsync(userId);
    public Task<ServiceResult> MakeAsync(string userId) => inner.MakeAsync(userId);
    public Task<ServiceResult> TurnOffAsync(string userId) => inner.TurnOffAsync(userId);
    public string Address(string token, string? siteUrl) => inner.Address(token, siteUrl);
}

public class FeedReadsLimitFactory() : LoggedTinyLimitFactory("CalendarFeed", 2);
public class UnknownFeedsLimitFactory() : LoggedTinyLimitFactory("CalendarFeedUnknown", 2);
public class TrimmedLinksLimitFactory() : LoggedTinyLimitFactory("CalendarFeedUnknown", 2);
public class GlobalFeedLimitFactory() : LoggedTinyLimitFactory("Global", 20);
public class CalendarButtonsLimitFactory() : LoggedTinyLimitFactory("CalendarLink", 3);

internal static class FeedLinks
{
    // A link for this demo person, made through My schedule's real form; returns its path.
    public static async Task<string> MakeAsync(SecretariArtFactory factory, string email)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInAsync(email);
        string html = WebUtility.HtmlDecode(await (await browser.SubmitFormAsync("/schedule", "/schedule/calendar-link", [])).Content.ReadAsStringAsync());
        string path = Regex.Match(html, @"/calendar/[A-Za-z0-9_-]{43}\.ics").Value;
        Assert.NotEqual("", path);
        return path;
    }

    public static HttpClient CalendarApp(SecretariArtFactory factory) =>
        factory.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = false });

    public static string MadeUp() => $"/calendar/{CalendarFeedService.NewToken()}.ics";

    public static void AssertNoTokenIn(CapturedLogs logs, params string[] paths)
    {
        Assert.Contains(logs.Lines, l => l.Contains("Rate limit hit on /calendar/…"));
        foreach (string path in paths)
        {
            string token = Regex.Match(path, @"/calendar/([^.]+)\.ics").Groups[1].Value;
            Assert.DoesNotContain(logs.Lines, l => l.Contains(token));
        }
    }
}

public class FeedReadsLimitTests(FeedReadsLimitFactory factory) : IClassFixture<FeedReadsLimitFactory>
{
    [Fact]
    public async Task ReadingOneLinkOverAndOver_IsStopped_PerLink_AndTheLogHasNoToken()
    {
        string giorgos = await FeedLinks.MakeAsync(factory, "giorgos@demo.secretariart.app");
        string dimitra = await FeedLinks.MakeAsync(factory, "dimitra@demo.secretariart.app");
        HttpClient app = FeedLinks.CalendarApp(factory);

        // Reads count (GETs, and HEADs), unlike the forms' limits.
        Assert.Equal(HttpStatusCode.OK, (await app.GetAsync(giorgos)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.SendAsync(new HttpRequestMessage(HttpMethod.Head, giorgos))).StatusCode);
        HttpResponseMessage stopped = await app.GetAsync(giorgos);

        Assert.Equal(HttpStatusCode.TooManyRequests, stopped.StatusCode);
        Assert.True(stopped.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        // Another person's link, from the same address (a calendar provider's server), is counted on its own.
        Assert.Equal(HttpStatusCode.OK, (await app.GetAsync(dimitra)).StatusCode);
        FeedLinks.AssertNoTokenIn(factory.Logs, giorgos, dimitra);
    }

    // Only real links get a counter of their own: a script sending made-up tokens can't fill memory with them.
    [Fact]
    public async Task MadeUpTokens_MakeNoCountersOfTheirOwn()
    {
        HttpClient app = FeedLinks.CalendarApp(factory);
        int before = factory.FeedLimits.LinkCountersMade;

        for (int i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await app.GetAsync(FeedLinks.MadeUp())).StatusCode);
        }

        Assert.Equal(before, factory.FeedLimits.LinkCountersMade);
        // A real link makes one.
        await app.GetAsync(await FeedLinks.MakeAsync(factory, "petros@demo.secretariart.app"));
        Assert.Equal(before + 1, factory.FeedLimits.LinkCountersMade);
    }
}

public class UnknownFeedsLimitTests(UnknownFeedsLimitFactory factory) : IClassFixture<UnknownFeedsLimitFactory>
{
    [Fact]
    public async Task GuessingTokens_IsStoppedPerAddress_WithoutLookingUpOnceOver()
    {
        string giorgos = await FeedLinks.MakeAsync(factory, "giorgos@demo.secretariart.app");
        HttpClient app = FeedLinks.CalendarApp(factory);
        // A real link is never counted as unknown, however often it's read.
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await app.GetAsync(giorgos)).StatusCode);
        }
        string[] guesses = Enumerable.Range(0, 3).Select(_ => FeedLinks.MadeUp()).ToArray();

        Assert.Equal(HttpStatusCode.NotFound, (await app.GetAsync(guesses[0])).StatusCode);
        // Something not even shaped like a token counts with them, and isn't looked up.
        int looked = factory.Lookups.Count;
        Assert.Equal(HttpStatusCode.NotFound, (await app.GetAsync("/calendar/guess.ics")).StatusCode);
        Assert.Equal(looked, factory.Lookups.Count);

        // Over: refused before any look-up, made-up token or real link alike, until the window frees up.
        HttpResponseMessage stopped = await app.GetAsync(guesses[2]);
        HttpResponseMessage realToo = await app.GetAsync(giorgos);

        Assert.Equal(HttpStatusCode.TooManyRequests, stopped.StatusCode);
        Assert.True(stopped.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Contains("Too many", WebUtility.HtmlDecode(await stopped.Content.ReadAsStringAsync()));
        Assert.Equal(HttpStatusCode.TooManyRequests, realToo.StatusCode);
        Assert.Equal(looked, factory.Lookups.Count);
        FeedLinks.AssertNoTokenIn(factory.Logs, [giorgos, .. guesses]);
    }
}

// QA C3 follow-up: the link with ".ics" trimmed (or anything else under /calendar/ that isn't the feed) is a plain 404
// and isn't counted with the unknown tokens: apps that trim it fetch from shared provider addresses, whose real feeds
// must not be refused because of it. Its own factory, so no other test has used up the address's budget.
public class TrimmedLinksLimitTests(TrimmedLinksLimitFactory factory) : IClassFixture<TrimmedLinksLimitFactory>
{
    [Fact]
    public async Task ManyTrimmedLinks_FromOneAddress_DontStopItsRealFeeds()
    {
        string giorgos = await FeedLinks.MakeAsync(factory, "giorgos@demo.secretariart.app");
        string trimmed = giorgos[..^".ics".Length];
        HttpClient app = FeedLinks.CalendarApp(factory);

        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await app.GetAsync(i % 2 == 0 ? trimmed : $"/calendar/x{i}")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await app.GetAsync(giorgos)).StatusCode);
        // The unknown-token budget (2) is untouched: a made-up token still gets its 404.
        Assert.Equal(HttpStatusCode.NotFound, (await app.GetAsync(FeedLinks.MadeUp())).StatusCode);
    }
}

// Calendar apps fetch from a few shared servers: the global flood guard per address leaves the links alone (they have
// their own limits), and still guards everything else.
public class GlobalFeedLimitTests(GlobalFeedLimitFactory factory) : IClassFixture<GlobalFeedLimitFactory>
{
    [Fact]
    public async Task TheFloodGuard_LeavesCalendarLinksAlone()
    {
        string giorgos = await FeedLinks.MakeAsync(factory, "giorgos@demo.secretariart.app");
        HttpClient app = FeedLinks.CalendarApp(factory);

        for (int i = 0; i < 30; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await app.GetAsync(giorgos)).StatusCode);
        }

        // Only the feed endpoint itself: any other address under /calendar/ is guarded as usual.
        HttpStatusCode last = HttpStatusCode.OK;
        for (int i = 0; i < 30 && last != HttpStatusCode.TooManyRequests; i++)
        {
            last = (await app.GetAsync("/calendar/x")).StatusCode;
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, last);
        // So is another method on the feed's own address (not the feed endpoint, which reads only).
        Assert.Equal(HttpStatusCode.TooManyRequests, (await app.PostAsync(giorgos, new FormUrlEncodedContent([]))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await app.GetAsync("/account/login")).StatusCode);
        // And the feed itself still reads.
        Assert.Equal(HttpStatusCode.OK, (await app.GetAsync(giorgos)).StatusCode);
    }
}

public class CalendarButtonsLimitTests(CalendarButtonsLimitFactory factory) : IClassFixture<CalendarButtonsLimitFactory>
{
    [Fact]
    public async Task MakeAndTurnOff_HaveAPerPersonLimit()
    {
        HttpClient giorgos = factory.CreateBrowser();
        await giorgos.SignInAsync("giorgos@demo.secretariart.app");

        Assert.Equal(HttpStatusCode.OK, (await giorgos.SubmitFormAsync("/schedule", "/schedule/calendar-link", [])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await giorgos.SubmitFormAsync("/schedule", "/schedule/calendar-link/off", [])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await giorgos.SubmitFormAsync("/schedule", "/schedule/calendar-link", [])).StatusCode);
        HttpResponseMessage stopped = await giorgos.SubmitFormAsync("/schedule", "/schedule/calendar-link/off", []);

        Assert.Equal(HttpStatusCode.TooManyRequests, stopped.StatusCode);
        // Opening My schedule isn't counted, and the link made last is still there.
        Assert.Equal(HttpStatusCode.OK, (await giorgos.GetAsync("/schedule")).StatusCode);
        Assert.True(factory.Query(db => db.CalendarFeeds.Any(f => f.User!.Email == "giorgos@demo.secretariart.app")));

        // Per person, not per address: someone else from the same address still can.
        HttpClient dimitra = factory.CreateBrowser();
        await dimitra.SignInAsync("dimitra@demo.secretariart.app");
        Assert.Equal(HttpStatusCode.OK, (await dimitra.SubmitFormAsync("/schedule", "/schedule/calendar-link", [])).StatusCode);
    }
}

// Removed from a school: the link stays while they still teach or study somewhere (that school just leaves the feed),
// and goes with their last such role, so coming back starts with no link. Its own app: people leave schools here.
public class CalendarFeedRemovalTests(SecretariArtFactory factory) : IClassFixture<SecretariArtFactory>
{
    private async Task RemoveAsync(string email, string schoolCode, MembershipRole role, string byEmail)
    {
        (int school, string userId, string byId) = factory.Query(db => (
            db.Organizations.Single(o => o.InviteCode == schoolCode).Id,
            db.Users.Single(u => u.Email == email).Id,
            db.Users.Single(u => u.Email == byEmail).Id));
        using IServiceScope scope = factory.Services.CreateScope();
        ServiceResult removed = await scope.ServiceProvider.GetRequiredService<IMembershipService>().RemoveAsync(school, userId, [role], byId);
        Assert.True(removed.Succeeded, removed.Error);
    }

    [Fact]
    public async Task RemovedFromOneSchoolOfTwo_ItsClassesLeaveTheFeed_AndTheLinkStillWorks()
    {
        const string dimitra = "dimitra@demo.secretariart.app";
        string link = await FeedLinks.MakeAsync(factory, dimitra);
        HttpClient app = FeedLinks.CalendarApp(factory);
        Assert.Contains("Patras Dance Studio", await app.GetStringAsync(link));

        // Still a teacher at Athens.
        await RemoveAsync(dimitra, "PATRAS26", MembershipRole.Student, "nikos@demo.secretariart.app");

        HttpResponseMessage after = await app.GetAsync(link);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        string text = await after.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Patras Dance Studio", text);
        Assert.Contains("Athens Drama School", text);
        Assert.True(factory.Query(db => db.CalendarFeeds.Any(f => f.User!.Email == dimitra)));
    }

    [Fact]
    public async Task RemovedFromTheirOnlySchool_TheLinkGoes_AndComingBackStartsWithNone()
    {
        HttpClient student = factory.CreateBrowser();
        string email = await student.RegisterNewUserAsync("Lefteris");
        await student.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student) });
        (int athens, int membershipId, string eleniId) = factory.Query(db => (
            db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id,
            db.Memberships.Single(m => m.User!.Email == email).Id,
            db.Users.Single(u => u.Email == "eleni@demo.secretariart.app").Id));
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Assert.True((await scope.ServiceProvider.GetRequiredService<IMembershipService>().ApproveAsync(athens, membershipId, eleniId)).Succeeded);
        }
        string html = WebUtility.HtmlDecode(await (await student.SubmitFormAsync("/schedule", "/schedule/calendar-link", [])).Content.ReadAsStringAsync());
        string link = Regex.Match(html, @"/calendar/[A-Za-z0-9_-]{43}\.ics").Value;
        HttpClient app = FeedLinks.CalendarApp(factory);
        Assert.Equal(HttpStatusCode.OK, (await app.GetAsync(link)).StatusCode);

        await RemoveAsync(email, "ATHENS26", MembershipRole.Student, "eleni@demo.secretariart.app");

        Assert.Equal(HttpStatusCode.NotFound, (await app.GetAsync(link)).StatusCode);
        Assert.False(factory.Query(db => db.CalendarFeeds.Any(f => f.User!.Email == email)));

        // Back at Athens: no link, until they make a new one.
        await student.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student) });
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Assert.True((await scope.ServiceProvider.GetRequiredService<IMembershipService>().ApproveAsync(athens, membershipId, eleniId)).Succeeded);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await app.GetAsync(link)).StatusCode);
        Assert.False(factory.Query(db => db.CalendarFeeds.Any(f => f.User!.Email == email)));
    }

    // A tab left open on My schedule after the person's only school removed them: pressing Make there makes nothing,
    // and says why.
    [Fact]
    public async Task AStaleTab_AfterTheLastRemoval_MakesNoLink()
    {
        HttpClient student = factory.CreateBrowser();
        string email = await student.RegisterNewUserAsync("Chrysa");
        await student.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student) });
        (int athens, int membershipId, string eleniId) = factory.Query(db => (
            db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id,
            db.Memberships.Single(m => m.User!.Email == email).Id,
            db.Users.Single(u => u.Email == "eleni@demo.secretariart.app").Id));
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Assert.True((await scope.ServiceProvider.GetRequiredService<IMembershipService>().ApproveAsync(athens, membershipId, eleniId)).Succeeded);
        }
        // The tab: My schedule, loaded while still a student, with its antiforgery token (the same for each of its
        // forms; this newcomer has no classes yet, so no card, but a crafted post needs only the token).
        string page = await student.GetStringAsync("/schedule");
        Match form = Regex.Match(page, @"name=""__RequestVerificationToken"" value=""([^""]+)""");
        Assert.True(form.Success, "No antiforgery token on My schedule.");

        await RemoveAsync(email, "ATHENS26", MembershipRole.Student, "eleni@demo.secretariart.app");
        HttpResponseMessage pressed = await student.PostAsync("/schedule/calendar-link",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = WebUtility.HtmlDecode(form.Groups[1].Value) }));

        Assert.Equal(HttpStatusCode.OK, pressed.StatusCode);
        Assert.Contains("You don't teach or study at any school now, so there are no classes to put in a calendar.",
            WebUtility.HtmlDecode(await pressed.Content.ReadAsStringAsync()));
        Assert.False(factory.Query(db => db.CalendarFeeds.Any(f => f.User!.Email == email)));
    }

    // An admin who is also a teacher, losing only the admin role, keeps the link (it's about classes).
    [Fact]
    public async Task LosingOnlyAnAdminRole_KeepsTheLink()
    {
        const string petros = "petros@demo.secretariart.app";
        (int athens, string petrosId, string eleniId) = factory.Query(db => (
            db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id,
            db.Users.Single(u => u.Email == petros).Id,
            db.Users.Single(u => u.Email == "eleni@demo.secretariart.app").Id));
        string link = await FeedLinks.MakeAsync(factory, petros);
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Assert.True((await scope.ServiceProvider.GetRequiredService<IMembershipService>().MakeAdminAsync(athens, petrosId, eleniId)).Succeeded);
        }

        await RemoveAsync(petros, "ATHENS26", MembershipRole.Admin, "eleni@demo.secretariart.app");

        Assert.Equal(HttpStatusCode.OK, (await FeedLinks.CalendarApp(factory).GetAsync(link)).StatusCode);
    }
}
