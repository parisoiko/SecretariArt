using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SecretariArt.Models;
using SecretariArt.Services;
using IcalCalendar = Ical.Net.Calendar;

namespace SecretariArt.Tests.Integration;

// Calendar milestone, step 2: the subscription link. Made, shown, made new and turned off through My schedule's real
// forms; fetched anonymously as a calendar app does, with no cookie. Its own app and database, seeded like the demo,
// with a public address set (so links must come from it, never from the request's Host), and every log line kept.
public partial class CalendarFeedTests(CalendarFeedTests.App factory) : IClassFixture<CalendarFeedTests.App>
{
    public const string PublicUrl = "https://school.example";

    public sealed class App : SecretariArtFactory
    {
        public CapturedLogs Logs { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Email:PublicUrl", PublicUrl);
            builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        }
    }

    private const string Giorgos = "giorgos@demo.secretariart.app";   // student, Athens (Greek in the demo)
    private const string Dimitra = "dimitra@demo.secretariart.app";   // teacher Athens, student Patras
    private const string Eleni = "eleni@demo.secretariart.app";       // admin, Athens

    private async Task<HttpClient> ReadingAsync(string email, string language)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInReadingAsync(email, language);
        return browser;
    }

    // Presses "Make a subscription link" (or "Make a new link") on My schedule, as a person would, and returns the
    // page it comes back to.
    private static async Task<string> MakeLinkAsync(HttpClient browser)
    {
        HttpResponseMessage response = await browser.SubmitFormAsync("/schedule", "/schedule/calendar-link", []);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("/schedule", response.RequestMessage!.RequestUri!.AbsolutePath);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static async Task<string> TurnOffAsync(HttpClient browser)
    {
        HttpResponseMessage response = await browser.SubmitFormAsync("/schedule", "/schedule/calendar-link/off", []);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    // The link as My schedule shows it, in its box.
    private static string ShownLink(string html)
    {
        Match box = Regex.Match(html, @"<input class=""form-control"" type=""text"" id=""calendar-link"" value=""([^""]+)""");
        Assert.True(box.Success, "No link on the page.");
        return box.Groups[1].Value;
    }

    private static string TokenOf(string link) => Regex.Match(link, @"/calendar/([A-Za-z0-9_-]{43})\.ics$").Groups[1].Value;

    // A calendar app: no cookie, no sign-in, its own idea of a language.
    private HttpClient CalendarApp(string acceptLanguage = "en-US")
    {
        HttpClient app = factory.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = false });
        app.DefaultRequestHeaders.AcceptLanguage.ParseAdd(acceptLanguage);
        return app;
    }

    private static string Path(string link) => new Uri(link).AbsolutePath;

    [Fact]
    public async Task MakingALink_ThroughTheCard_ShowsIt_WithCopyOpenNewAndTurnOff()
    {
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient giorgos = await ReadingAsync(Giorgos, Languages.English);
        await TurnOffAsync(giorgos);
        string before = WebUtility.HtmlDecode(await giorgos.GetStringAsync("/schedule"));
        Assert.Contains("Make a subscription link", before);
        Assert.Contains(@"<form action=""schedule/calendar-link"" method=""post"">", before);
        Assert.DoesNotContain("calendar-link-private", before);

        string html = await MakeLinkAsync(giorgos);

        Assert.Contains("Your calendar link is ready: add it to your calendar app.", html);
        string link = ShownLink(html);
        Assert.Matches($@"^{Regex.Escape(PublicUrl)}/calendar/[A-Za-z0-9_-]{{43}}\.ics$", link);
        Assert.Equal(factory.Query(db => db.CalendarFeeds.Single(f => f.User!.Email == Giorgos).Token), TokenOf(link));
        // Open in calendar app: the same address as webcal://.
        Assert.Contains($@"href=""webcal://school.example/calendar/{TokenOf(link)}.ics""", html);
        // Copy: the island, whose first paint is nothing (LiveOnly), with the link to copy.
        Assert.Matches(@"<!--Blazor:\{""type"":""webassembly""[^>]*CopyLinkButton", html);
        // Make a new link and Turn off ask first, in words of their own.
        Assert.Contains(@"data-confirm=""Make a new link? The old one stops working at once", html);
        Assert.Contains(@"data-confirm=""Turn off your calendar link?", html);
        Assert.Contains(@"<form action=""schedule/calendar-link/off"" method=""post"">", html);
        Assert.Contains("If someone else may have it, make a new one.", html);
        Assert.Contains("notifications and emails are still how you hear about a change", html);
        // The download is still there.
        Assert.Contains(@"href=""schedule/calendar.ics""", html);

        // Shown again on the next visit (a laptop added after the phone), never cached.
        HttpResponseMessage again = await giorgos.GetAsync("/schedule");
        Assert.True(again.Headers.CacheControl!.NoStore);
        Assert.Equal(link, ShownLink(WebUtility.HtmlDecode(await again.Content.ReadAsStringAsync())));
    }

    [Fact]
    public async Task ACalendarApp_FetchesTheLink_WithNoCookie_InTheOwnersSavedLanguage()
    {
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient giorgos = await ReadingAsync(Giorgos, Languages.English);
        string link = ShownLink(await MakeLinkAsync(giorgos));
        // Giorgos reads the site in English today, but his saved language is Greek: the calendar is Greek, whatever
        // the calendar app's own language.
        factory.SetLanguage(Giorgos, Languages.Greek);

        HttpResponseMessage response = await CalendarApp("en-US").GetAsync(Path(link));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/calendar", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType.CharSet);
        Assert.True(response.Headers.CacheControl!.Private);
        Assert.Equal(TimeSpan.FromSeconds(900), response.Headers.CacheControl.MaxAge);
        Assert.Equal("noindex", response.Headers.GetValues("X-Robots-Tag").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.False(response.Headers.Contains("Set-Cookie"));
        // Opened in a browser: shown, and if saved, under the download's name, never the token (QA C5).
        Assert.Equal("inline", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("secretariart-classes.ics", response.Content.Headers.ContentDisposition.FileName!.Trim('"'));
        Assert.DoesNotContain(TokenOf(link), response.Content.Headers.ContentDisposition.ToString());
        string text = await response.Content.ReadAsStringAsync();
        Assert.Contains("X-WR-CALNAME:SecretariArt: Τα μαθήματά μου", text);
        IcalCalendar calendar = IcalCalendar.Load(text)!;
        Assert.NotEmpty(calendar.Events);
        Assert.All(calendar.Events, e => Assert.EndsWith(", Athens Drama School", e.Location));

        // HEAD answers too (some calendar apps check before fetching).
        HttpResponseMessage head = await CalendarApp().SendAsync(new HttpRequestMessage(HttpMethod.Head, Path(link)));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
    }

    // Links inside the calendar come from Email:PublicUrl, never from the Host the request names.
    [Fact]
    public async Task TheFeedsLinks_ComeFromThePublicAddress_NotTheRequestsHost()
    {
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient giorgos = await ReadingAsync(Giorgos, Languages.English);
        string link = ShownLink(await MakeLinkAsync(giorgos));

        string text = await CalendarApp().GetStringAsync($"http://evil.example{Path(link)}");

        Assert.DoesNotContain("evil.example", text);
        Assert.All(IcalCalendar.Load(text)!.Events, e => Assert.Contains($"{PublicUrl}/schedule", e.Description));
        // And the page shows the public address too, whatever the Host.
        Assert.DoesNotContain("evil.example", await giorgos.GetStringAsync("http://evil.example/schedule"));
    }

    [Fact]
    public async Task ANewLink_StopsTheOldOne_AndTurningOff_StopsTheLink_LikeAMadeUpOne()
    {
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient dimitra = await ReadingAsync(Dimitra, Languages.English);
        string first = ShownLink(await MakeLinkAsync(dimitra));
        Assert.Equal(HttpStatusCode.OK, (await CalendarApp().GetAsync(Path(first))).StatusCode);

        string renewedPage = await MakeLinkAsync(dimitra);

        Assert.Contains("Here's your new calendar link. The old one no longer works.", renewedPage);
        string second = ShownLink(renewedPage);
        Assert.NotEqual(first, second);
        HttpResponseMessage old = await CalendarApp().GetAsync(Path(first));
        Assert.Equal(HttpStatusCode.OK, (await CalendarApp().GetAsync(Path(second))).StatusCode);

        string offPage = await TurnOffAsync(dimitra);

        Assert.Contains("Your calendar link is turned off and no longer works.", offPage);
        Assert.Contains("Make a subscription link", offPage);
        Assert.DoesNotContain(TokenOf(second), offPage);
        HttpResponseMessage turnedOff = await CalendarApp().GetAsync(Path(second));
        HttpResponseMessage madeUp = await CalendarApp().GetAsync($"/calendar/{CalendarFeedService.NewToken()}.ics");

        // The same answer whichever it is: nothing tells a link that once worked from one that never did.
        foreach (HttpResponseMessage gone in new[] { old, turnedOff, madeUp })
        {
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
            Assert.Equal("noindex", gone.Headers.GetValues("X-Robots-Tag").Single());
            Assert.Equal("no-referrer", gone.Headers.GetValues("Referrer-Policy").Single());
        }
        string[] bodies = await Task.WhenAll(new[] { old, turnedOff, madeUp }.Select(async r => Comparable(await r.Content.ReadAsStringAsync())));
        Assert.Equal(bodies[2], bodies[0]);
        Assert.Equal(bodies[2], bodies[1]);
        Assert.Equal(string.Join("|", madeUp.Content.Headers.Select(h => h.Key).Order()), string.Join("|", old.Content.Headers.Select(h => h.Key).Order()));
        // Not something shaped like a token either.
        Assert.Equal(HttpStatusCode.NotFound, (await CalendarApp().GetAsync("/calendar/not-a-token.ics")).StatusCode);
    }

    // The 404 page carries a fresh antiforgery token (its language switch) on every request, and the address asked for
    // (where the switch comes back to): everything else is the same.
    private static string Comparable(string html) => AskedFor().Replace(AntiforgeryValue().Replace(html, "value=\"…\""), "/calendar/…");

    [GeneratedRegex(@"value=""CfDJ8[^""]*""")]
    private static partial Regex AntiforgeryValue();

    [GeneratedRegex(@"/calendar/[A-Za-z0-9_-]{43}(\.ics)?")]
    private static partial Regex AskedFor();

    // QA C3: the live link with ".ics" cut off (some apps trim it), or anything else under /calendar/, signed out: the
    // same ordinary 404 as a made-up token, never a trip to sign-in carrying the token in ReturnUrl.
    [Fact]
    public async Task TheLinkWithoutItsEnding_IsTheOrdinary404_NeverSignIn()
    {
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient giorgos = await ReadingAsync(Giorgos, Languages.English);
        string token = TokenOf(ShownLink(await MakeLinkAsync(giorgos)));

        HttpResponseMessage madeUp = await CalendarApp().GetAsync($"/calendar/{CalendarFeedService.NewToken()}.ics");
        foreach (string path in new[] { $"/calendar/{token}", $"/calendar/{token}/", $"/calendar/{token}.ics/extra" })
        {
            HttpResponseMessage response = await CalendarApp().GetAsync(path);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Null(response.Headers.Location);
            Assert.Equal("noindex", response.Headers.GetValues("X-Robots-Tag").Single());
            Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
            string body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("ReturnUrl=%2Fcalendar", body, StringComparison.OrdinalIgnoreCase);
            if (path == $"/calendar/{token}")
            {
                Assert.Equal(Comparable(await madeUp.Content.ReadAsStringAsync()), Comparable(body));
            }
        }
        // A POST there doesn't reach sign-in either.
        HttpResponseMessage posted = await CalendarApp().PostAsync($"/calendar/{token}", new StringContent(""));
        Assert.Equal(HttpStatusCode.NotFound, posted.StatusCode);
        Assert.Null(posted.Headers.Location);
    }

    [Fact]
    public async Task SomeoneElsesFeed_HoldsOnlyTheirClasses_AndNoOnesNameOrAddress()
    {
        using IDisposable _ = factory.KeepingLanguages();
        string giorgosLink = ShownLink(await MakeLinkAsync(await ReadingAsync(Giorgos, Languages.English)));
        string dimitraLink = ShownLink(await MakeLinkAsync(await ReadingAsync(Dimitra, Languages.English)));
        factory.SetLanguage(Giorgos, Languages.English);
        factory.SetLanguage(Dimitra, Languages.English);

        string giorgos = await CalendarApp().GetStringAsync(Path(giorgosLink));
        string dimitra = await CalendarApp().GetStringAsync(Path(dimitraLink));

        // Giorgos studies at Athens only: no Patras, no teaching. Dimitra has both.
        Assert.DoesNotContain("Patras Dance Studio", giorgos);
        Assert.DoesNotContain("Teaching: ", giorgos);
        Assert.Contains("Patras Dance Studio", dimitra);
        Assert.Contains("Teaching: ", dimitra);
        var giorgosUids = IcalCalendar.Load(giorgos)!.Events.Select(e => e.Uid).ToHashSet();
        Assert.DoesNotContain(IcalCalendar.Load(dimitra)!.Events, e => e.Uid!.StartsWith("checkin-") && giorgosUids.Contains(e.Uid));
        // No one's name or address, the owner's included.
        string[] people = factory.Query(db => db.Users.AsEnumerable().SelectMany(u => new[] { u.FullName, u.LastName, u.Email! }).ToArray());
        foreach (string calendar in new[] { giorgos, dimitra })
        {
            Assert.DoesNotContain(people, p => !string.IsNullOrEmpty(p) && calendar.Contains(p));
        }
        // Signed in as someone else changes nothing: the token decides.
        HttpClient eleni = await ReadingAsync(Eleni, Languages.English);
        Assert.DoesNotContain("Patras Dance Studio", await eleni.GetStringAsync(Path(giorgosLink)));
    }

    [Fact]
    public async Task TheButtons_NeedSignInAndTheFormsToken()
    {
        HttpClient signedOut = factory.CreateBrowser(followRedirects: false);
        HttpResponseMessage response = await signedOut.PostAsync("/schedule/calendar-link", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/account/login", response.Headers.Location!.PathAndQuery);

        // Signed in, but posted by a script without the form's token (another site's page): refused, nothing made.
        HttpClient petros = factory.CreateBrowser(followRedirects: false);
        await petros.SignInAsync("petros@demo.secretariart.app");
        Assert.Equal(HttpStatusCode.BadRequest, (await petros.PostAsync("/schedule/calendar-link", new FormUrlEncodedContent([]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await petros.PostAsync("/schedule/calendar-link/off", new FormUrlEncodedContent([]))).StatusCode);
        Assert.False(factory.Query(db => db.CalendarFeeds.Any(f => f.User!.Email == "petros@demo.secretariart.app")));
    }

    // The card in Greek, with a link: no English left (the products' names are marked lang="en"; addresses aren't words).
    [Fact]
    public async Task TheCardWithALink_InGreek_HasNoEnglishLeft()
    {
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient giorgos = await ReadingAsync(Giorgos, Languages.Greek);
        await TurnOffAsync(giorgos);
        string html = await (await giorgos.SubmitFormAsync("/schedule", "/schedule/calendar-link", [])).Content.ReadAsStringAsync();
        string[] typed = factory.Query(db =>
            db.Organizations.Select(o => o.Name).Concat(db.Courses.Select(c => c.Name)).Concat(db.CourseGroups.Select(g => g.Name))
                .Concat(db.Classrooms.Select(c => c.Name)).ToList()
                .Concat(db.Users.AsEnumerable().SelectMany(u => new[] { u.FullName, u.FirstName, u.Initials })).Distinct().ToArray());

        Assert.Contains("Ο σύνδεσμος του ημερολογίου σας είναι έτοιμος", WebUtility.HtmlDecode(html));
        Assert.Contains("Ορίστε", WebUtility.HtmlDecode(await (await giorgos.SubmitFormAsync("/schedule", "/schedule/calendar-link", [])).Content.ReadAsStringAsync()));
        Assert.Empty(GreekAccountPagesTests.EnglishWords(html, typed));

        // The check can fail: the same card in English.
        HttpClient english = await ReadingAsync(Giorgos, Languages.English);
        Assert.Contains("Anyone", GreekAccountPagesTests.EnglishWords(await english.GetStringAsync("/schedule"), typed));
    }

    // Nothing the app logs holds a token: not the fetches, not the refusals.
    [Fact]
    public async Task TheLogs_NeverHoldTheToken()
    {
        using IDisposable _ = factory.KeepingLanguages();
        string link = ShownLink(await MakeLinkAsync(await ReadingAsync(Giorgos, Languages.English)));
        string token = TokenOf(link);
        await CalendarApp().GetAsync(Path(link));
        await CalendarApp().GetAsync($"/calendar/{CalendarFeedService.NewToken()}.ics");

        Assert.NotEmpty(factory.Logs.Lines);
        Assert.DoesNotContain(factory.Logs.Lines, l => l.Contains(token));
    }
}

// Every log line the app writes, as configured (Microsoft.AspNetCore at Warning, the rest at Information), with its
// exception: what a deployment's log would hold.
public sealed class CapturedLogs : ILoggerProvider
{
    public ConcurrentQueue<string> Queue { get; } = new();

    public IReadOnlyList<string> Lines => Queue.ToList();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose() { }

    private sealed class Logger(CapturedLogs logs, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            logs.Queue.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {exception}");
    }
}
