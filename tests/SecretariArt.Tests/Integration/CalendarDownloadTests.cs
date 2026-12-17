using System.Net;
using System.Text.RegularExpressions;
using Ical.Net.CalendarComponents;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Models;
using IcalCalendar = Ical.Net.Calendar;

namespace SecretariArt.Tests.Integration;

// Calendar milestone, step 1: "Download for your calendar" on My schedule (GET /schedule/calendar.ics), as the demo
// people have it: the signed-in person's own classes as a file, in their saved language, never cached. Its own app
// and database, seeded like the demo.
public partial class CalendarDownloadTests(SecretariArtFactory factory) : IClassFixture<SecretariArtFactory>
{
    private const string Giorgos = "giorgos@demo.secretariart.app";   // student, Athens
    private const string Dimitra = "dimitra@demo.secretariart.app";   // teacher Athens, student Patras
    private const string Petros = "petros@demo.secretariart.app";     // teacher, Athens
    private const string Eleni = "eleni@demo.secretariart.app";       // admin, Athens: no classes of her own
    private const string Path = "/schedule/calendar.ics";

    private async Task<HttpClient> ReadingAsync(string email, string language)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInReadingAsync(email, language);
        return browser;
    }

    private static IcalCalendar Parse(string text) => IcalCalendar.Load(text)!;

    [Fact]
    public async Task TheDownload_IsAnIcsFile_NotCached_WithTheirOwnClasses()
    {
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient giorgos = await ReadingAsync(Giorgos, Languages.Greek);

        HttpResponseMessage response = await giorgos.GetAsync(Path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/calendar", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType.CharSet);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("secretariart-classes.ics", response.Content.Headers.ContentDisposition.FileName?.Trim('"'));
        Assert.True(response.Headers.CacheControl!.NoStore);
        byte[] bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..], "No byte-order mark.");
        string text = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.StartsWith("BEGIN:VCALENDAR\r\n", text);

        IcalCalendar calendar = Parse(text);
        Assert.NotEmpty(calendar.Events);
        // Giorgos studies at Athens only, and teaches nothing.
        Assert.All(calendar.Events, e => Assert.EndsWith(", Athens Drama School", e.Location));
        Assert.DoesNotContain(calendar.Events, e => e.Summary!.StartsWith("Διδασκαλία"));
        Assert.Contains("X-WR-CALNAME:SecretariArt: Τα μαθήματά μου", text);
        // The UIDs have a fixed end, whatever the site's address, and never name the person.
        Assert.All(calendar.Events, e => Assert.Matches(@"^(class|checkin)-\d+@secretariart$", e.Uid!));
    }

    [Fact]
    public async Task Dimitra_GetsBothSchools_AndHerAthensClassesAsTeaching()
    {
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient dimitra = await ReadingAsync(Dimitra, Languages.Greek);

        IcalCalendar calendar = Parse(await dimitra.GetStringAsync(Path));

        Assert.Contains(calendar.Events, e => e.Location!.EndsWith(", Patras Dance Studio"));
        var athens = calendar.Events.Where(e => e.Location!.EndsWith(", Athens Drama School")).ToList();
        Assert.NotEmpty(athens);
        Assert.All(athens, e => Assert.StartsWith("Διδασκαλία: ", e.Summary));
    }

    [Fact]
    public async Task TheFile_FollowsTheSavedLanguage_NotThePages()
    {
        using IDisposable _ = factory.KeepingLanguages();
        // Signed in reading Greek (the culture cookie says Greek), then the account's language is English: the file is
        // English, as a calendar app fetching without a cookie would get it.
        HttpClient petros = await ReadingAsync(Petros, Languages.Greek);
        factory.SetLanguage(Petros, Languages.English);

        string text = await petros.GetStringAsync(Path);

        Assert.Contains("X-WR-CALNAME:SecretariArt: My classes", text);
        Assert.All(Parse(text).Events, e => Assert.StartsWith("Teaching: ", e.Summary));
    }

    [Fact]
    public async Task SignedOut_TheDownloadAsksToSignIn()
    {
        HttpResponseMessage response = await factory.CreateBrowser(followRedirects: false).GetAsync(Path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/account/login", response.Headers.Location!.PathAndQuery);
    }

    [Fact]
    public async Task MySchedule_HasTheDownloadCard_ForSomeoneWithClasses()
    {
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient giorgos = await ReadingAsync(Giorgos, Languages.English);

        string html = WebUtility.HtmlDecode(await giorgos.GetStringAsync("/schedule"));

        Assert.Contains("Your classes in your calendar", html);
        Assert.Matches(@"<a class=""btn btn-outline-primary"" href=""schedule/calendar.ics"" download data-enhance-nav=""false""", html);
        Assert.Contains("download it again", html);
        // Only on the week: the other tabs are about something else (Dimitra checks in to Contemporary at Patras).
        HttpClient dimitra = await ReadingAsync(Dimitra, Languages.English);
        Assert.Contains("calendar.ics", await dimitra.GetStringAsync("/schedule"));
        Assert.DoesNotContain("calendar.ics", await dimitra.GetStringAsync("/schedule?tab=book"));

        // An admin with no classes has no schedule page, and her download is an empty calendar.
        HttpClient eleni = await ReadingAsync(Eleni, Languages.English);
        Assert.Empty(Parse(await eleni.GetStringAsync(Path)).Events);
    }

    [Fact]
    public async Task MySchedule_OffersNoDownload_WhenTheFileWouldBeEmpty()
    {
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient giorgos = await ReadingAsync(Giorgos, Languages.English);
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        DateOnly? termEnds = factory.Query(db => db.OrganizationRules.Single(r => r.OrganizationId == athens).TermEnds);
        try
        {
            // Athens' term ended over a week ago: Giorgos still sees his week, but there's nothing to put in a calendar.
            DateOnly ended = DateOnly.FromDateTime(factory.UtcNow).AddDays(-8);
            factory.Query(db => db.OrganizationRules.Where(r => r.OrganizationId == athens)
                .ExecuteUpdate(set => set.SetProperty(r => r.TermEnds, ended)));

            string html = await giorgos.GetStringAsync("/schedule");

            Assert.DoesNotContain("calendar.ics", html);
            Assert.Empty(Parse(await giorgos.GetStringAsync(Path)).Events);
        }
        finally
        {
            factory.Query(db => db.OrganizationRules.Where(r => r.OrganizationId == athens)
                .ExecuteUpdate(set => set.SetProperty(r => r.TermEnds, termEnds)));
        }
    }

    // "No English left" in a Greek person's file: the calendar's name and every event's words, with what the schools
    // typed (school, course, group and room names), the site's name and the link taken out, hold no Latin letter.
    [Fact]
    public async Task AGreekFile_HasNoEnglishLeft()
    {
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient dimitra = await ReadingAsync(Dimitra, Languages.Greek);

        Assert.Empty(EnglishIn(await dimitra.GetStringAsync(Path)));

        // The detector still finds English: the same person's file in English.
        factory.SetLanguage(Dimitra, Languages.English);
        Assert.NotEmpty(EnglishIn(await dimitra.GetStringAsync(Path)));
    }

    private List<string> EnglishIn(string text)
    {
        string[] typed = factory.Query(db =>
            db.Organizations.Select(o => o.Name).Concat(db.Courses.Select(c => c.Name))
                .Concat(db.CourseGroups.Select(g => g.Name)).Concat(db.Classrooms.Select(c => c.Name)).ToList())
            .Distinct().OrderByDescending(w => w.Length).ToArray();
        IcalCalendar calendar = Parse(text);
        IEnumerable<string> words = [(string)calendar.Properties["X-WR-CALNAME"]!.Value!, .. calendar.Events.SelectMany(e => new[] { e.Summary!, e.Location!, e.Description! })];
        var left = new List<string>();
        foreach (string word in words)
        {
            string rest = Link().Replace(word, " ").Replace("SecretariArt", " ");
            foreach (string name in typed)
            {
                rest = rest.Replace(name, " ");
            }
            if (Latin().IsMatch(rest))
            {
                left.Add($"{word} → {rest}");
            }
        }
        return left;
    }

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex Link();

    [GeneratedRegex("[A-Za-z]")]
    private static partial Regex Latin();
}
