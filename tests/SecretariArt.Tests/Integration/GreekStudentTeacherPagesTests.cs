using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Models;

namespace SecretariArt.Tests.Integration;

// Greek step 3: the pages a student and a teacher use (Home in every role's view, My schedule with its week, clash
// warnings, check-ins, availability and "Who's coming" with a class's roster, My payments, the bell's page), read in
// Greek as the demo people see them. Its own app and database, seeded like the demo and left as seeded by other tests,
// so Dimitra's Tuesday 18:00 clash and her check-ins are there to read.
// "No English left" (GreekAccountPagesTests' check) allows, beside the site's name and "email", what the schools and
// people typed (names of schools, cities, courses, bundles, groups, rooms, discounts, people), read from the database,
// and text marked lang="en": the bell's notices written in English (the demo's, from before Greek step 6).
public class GreekStudentTeacherPagesTests(GreekStudentTeacherPagesTests.App factory) : IClassFixture<GreekStudentTeacherPagesTests.App>
{
    // The demo, with the platform admin named like a person rather than "Platform Admin": names are allowed English,
    // and those two are words the pages use ("Admin" on a role badge).
    public sealed class App : SecretariArtFactory
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("PlatformAdmin:FirstName", "Platon");
            builder.UseSetting("PlatformAdmin:LastName", "Kostopoulos");
        }
    }

    private const string Giorgos = "giorgos@demo.secretariart.app";   // student, Athens
    private const string Dimitra = "dimitra@demo.secretariart.app";   // teacher Athens, student Patras
    private const string Petros = "petros@demo.secretariart.app";     // teacher, Athens
    private const string Elena = "elena@demo.secretariart.app";       // teacher of the per-class Contemporary, Patras
    private const string Eleni = "eleni@demo.secretariart.app";       // admin, Athens (Katerina's request waits)
    private const string Katerina = "katerina@demo.secretariart.app"; // waiting to join Athens
    private const string Sofia = "sofia@demo.secretariart.app";       // her organisation request waits
    private const string Platform = "platform@demo.secretariart.app";

    // Signed in with a Greek browser and Ελληνικά pressed on Sign in (since step 8 some demo people have a language
    // of their own, which signing in would bring back).
    private async Task<HttpClient> GreekAsync(string email)
    {
        HttpClient browser = factory.CreateBrowser();
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd("el-GR");
        await browser.SignInReadingAsync(email, Languages.Greek);
        return browser;
    }

    private static async Task<string> TextAsync(HttpResponseMessage response) => WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    // What the schools and people typed: shown as typed in every language.
    private string[] Typed() => factory.Query(db =>
    {
        IEnumerable<string?> words =
        [
            .. db.Organizations.Select(o => o.Name), .. db.Organizations.Select(o => o.City), .. db.Courses.Select(c => c.Name),
            .. db.Bundles.Select(b => b.Name), .. db.CourseGroups.Select(g => g.Name), .. db.Classrooms.Select(c => c.Name),
            .. db.Discounts.Select(d => d.Name), .. db.StudentDiscounts.Select(d => d.Reason), .. db.Charges.Select(c => c.DiscountNote),
            // Only what an admin typed: an automatic charge's words are ours, and must be Greek.
            .. db.Charges.Where(c => c.Kind == ChargeKind.Other).Select(c => c.Description), .. db.Charges.Select(c => c.CancelReason),
            // People by their whole name; first names and initials only for someone who belongs to a school (step 4
            // review): never a last name alone, which could open a word of ours ("Platform Admin", "Anna Tester").
            .. db.Users.AsEnumerable().Select(u => u.FullName),
            // (or who reads their own Home here, signed in: Sofia, waiting for her organisation, and the platform admin).
            .. db.Users.Where(u => db.Memberships.Any(m => m.UserId == u.Id) || u.Email == Sofia || u.Email == Platform)
                .AsEnumerable().SelectMany(u => new[] { u.FirstName, u.Initials }),
        ];
        return words.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w!).Distinct().ToArray();
    });

    [Fact]
    public async Task StudentAndTeacherPages_InGreek_HaveNoEnglishLeft()
    {
        var pages = new List<(string What, string Html)>();
        async Task Get(HttpClient browser, string what, string url)
        {
            HttpResponseMessage response = await browser.GetAsync(url);
            Assert.True(response.IsSuccessStatusCode, $"{what}: {response.StatusCode}");
            pages.Add((what, await response.Content.ReadAsStringAsync()));
        }
        async Task<string> Post(HttpClient browser, string what, string page, string action, Dictionary<string, string> fields)
        {
            string html = await (await browser.SubmitFormAsync(page, action, fields)).Content.ReadAsStringAsync();
            pages.Add((what, html));
            return WebUtility.HtmlDecode(html);
        }

        HttpClient giorgos = await GreekAsync(Giorgos);
        await Get(giorgos, "Giorgos: Home", "/");
        await Get(giorgos, "Giorgos: Schedule", "/schedule");
        await Get(giorgos, "Giorgos: Payments", "/payments");
        await Get(giorgos, "Giorgos: Notifications", "/notifications");

        HttpClient dimitra = await GreekAsync(Dimitra);
        await Get(dimitra, "Dimitra: Home", "/");
        await Get(dimitra, "Dimitra: Schedule", "/schedule");
        await Get(dimitra, "Dimitra: Availability", "/schedule?tab=availability");
        await Get(dimitra, "Dimitra: Check in", "/schedule?tab=book");
        await Get(dimitra, "Dimitra: Payments", "/payments");
        await Get(dimitra, "Dimitra: Notifications", "/notifications");

        // A check-in done in Greek, and cancelled again.
        string book = await dimitra.GetStringAsync("/schedule?tab=book");
        string value = Regex.Match(book, @"form=""book"" name=""Book"" value=""([^""]+)""").Groups[1].Value;
        Assert.NotEmpty(value);
        string checkedIn = await Post(dimitra, "Dimitra: checked in", "/schedule?tab=book", "/schedule?tab=book",
            new() { ["_handler"] = "book", ["Book"] = value });
        Assert.Contains("Δηλώσατε παρουσία στην ώρα μαθήματος Contemporary", checkedIn);
        string bookingId = Regex.Match(WebUtility.HtmlDecode(await dimitra.GetStringAsync("/schedule?tab=book")),
            @"name=""CancelBookingId"" value=""(\d+)""").Groups[1].Value;
        string cancelled = await Post(dimitra, "Dimitra: check-in cancelled", "/schedule?tab=book", "/schedule?tab=book",
            new() { ["_handler"] = "cancel-booking", ["CancelBookingId"] = bookingId });
        Assert.Contains("ακυρώθηκε", cancelled);

        // Availability: refused under its field, then saved, then removed again (back as seeded).
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        string refused = await Post(dimitra, "Dimitra: availability refused", "/schedule?tab=availability", "/schedule/availability",
            new() { ["OrganizationId"] = athens.ToString(), ["Day"] = nameof(DayOfWeek.Wednesday), ["From"] = "15:00", ["To"] = "14:00" });
        Assert.Contains("Η ώρα λήξης πρέπει να είναι μετά την ώρα έναρξης.", refused);
        string saved = await Post(dimitra, "Dimitra: availability saved", "/schedule?tab=availability", "/schedule/availability",
            new() { ["OrganizationId"] = athens.ToString(), ["Day"] = nameof(DayOfWeek.Saturday), ["From"] = "10:00", ["To"] = "12:00" });
        Assert.Contains("Αποθηκεύτηκε: Σάββατο 10:00–12:00.", saved);
        int slot = factory.Query(db => db.TeacherAvailability.Single(a => a.Day == DayOfWeek.Saturday && a.Teacher!.Email == Dimitra).Id);
        string removed = await Post(dimitra, "Dimitra: availability removed", "/schedule?tab=availability", "/schedule?tab=availability",
            new() { ["_handler"] = "remove-availability", ["RemoveAvailabilityId"] = slot.ToString() });
        Assert.Contains("Αφαιρέθηκε: Σάββατο 10:00–12:00.", removed);

        HttpClient petros = await GreekAsync(Petros);
        await Get(petros, "Petros: Home", "/");
        await Get(petros, "Petros: Schedule", "/schedule");
        await Get(petros, "Petros: Availability", "/schedule?tab=availability");
        await Get(petros, "Petros: Notifications", "/notifications");

        HttpClient elena = await GreekAsync(Elena);
        await Get(elena, "Elena: Who's coming", "/schedule?tab=check-ins");
        string coming = await elena.GetStringAsync("/schedule?tab=check-ins");
        List<string> rosters = Regex.Matches(coming, @"href=""(schedule/check-ins/[^""]+)""").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(rosters);
        foreach (string roster in rosters.Take(3))
        {
            await Get(elena, $"Elena: roster {roster}", "/" + roster);
            // QA L3: "… places taken." and the next sentence are two sentences, with a space between them.
            Assert.Matches(@"</strong> [^<]+\. <span class=""text-muted"">", pages[^1].Html);
        }

        // Home as everyone else sees it: an admin with a request waiting, someone waiting to join, someone waiting for
        // their organisation, the platform admin.
        await Get(await GreekAsync(Eleni), "Eleni: Home", "/");
        await Get(await GreekAsync(Katerina), "Katerina: Home", "/");
        await Get(await GreekAsync(Sofia), "Sofia: Home", "/");
        await Get(await GreekAsync(Platform), "Platform: Home", "/");

        string[] typed = Typed();
        var problems = pages
            .Select(p => (p.What, Lang: Regex.Match(p.Html, "<html lang=\"([^\"]*)\"").Groups[1].Value,
                Words: GreekAccountPagesTests.EnglishWords(p.Html, typed)))
            .Where(p => p.Lang != "el-GR" || p.Words.Count > 0)
            .Select(p => $"{p.What} ({p.Lang}): {string.Join(", ", p.Words)}")
            .ToList();
        Assert.True(problems.Count == 0, "English left on Greek pages:\n" + string.Join("\n", problems));
        Assert.True(pages.Count >= 24, $"Only {pages.Count} pages read.");
        Assert.Contains(pages, p => p.What.StartsWith("Elena: roster"));
    }

    // Dimitra teaches at Athens on Tuesdays at 18:00 while her Patras ballet class runs (demo data): the warning says,
    // in Greek, exactly what it said in English: the other class's course, its school and its times, nothing more.
    [Fact]
    public async Task DimitrasClash_IsWarnedInGreek_NamingTheSameThings()
    {
        string greek = await TextAsync(await (await GreekAsync(Dimitra)).GetAsync("/schedule"));
        HttpClient english = factory.CreateBrowser();
        await english.SignInReadingAsync(Dimitra, Languages.English);
        string inEnglish = await TextAsync(await english.GetAsync("/schedule"));

        Match en = Regex.Match(inEnglish, @"Clashes with (.+?) at (.+?) \((\d\d:\d\d)–(\d\d:\d\d)\)\.");
        Assert.True(en.Success, "No clash in English.");
        Match el = Regex.Match(greek, @"Συγκρούεται με ώρα του μαθήματος (.+?) στη σχολή (.+?) \((\d\d:\d\d)–(\d\d:\d\d)\)\.");
        Assert.True(el.Success, "No clash in Greek.");
        Assert.Equal(en.Groups.Values.Skip(1).Select(g => g.Value), el.Groups.Values.Skip(1).Select(g => g.Value));
        Assert.Matches(@"\d ώρ(α|ες) μαθήματος συγκρού", greek);
        Assert.Contains("Τρίτη 18:00", greek);
    }

    // One stored fee, worded for each reader: Giorgos (Greek) on My payments, Eleni (English) on his page in the books.
    [Fact]
    public async Task ThisMonthsFee_ReadsInEachReadersLanguage()
    {
        HttpClient giorgos = await GreekAsync(Giorgos);
        string mine = await TextAsync(await giorgos.GetAsync("/payments"));
        DateOnly month = factory.Query(db => db.Charges.Where(c => c.Student!.Email == Giorgos && c.Kind == ChargeKind.Bundle).Max(c => c.Month!.Value));
        (string? item, string stored) = factory.Query(db => db.Charges
            .Where(c => c.Student!.Email == Giorgos && c.Kind == ChargeKind.Bundle && c.Month == month)
            .Select(c => new ValueTuple<string?, string>(c.ItemName, c.Description)).Single());

        Assert.Equal("Year 1 – Acting", item);
        Assert.Equal("", stored);
        Assert.Contains($"Year 1 – Acting (πακέτο μαθημάτων), {DisplayNames.MonthName(month, TestCulture.Greek)}", mine);
        Assert.Contains("180,00\u00a0€", mine);

        HttpClient eleni = factory.CreateBrowser();
        await eleni.SignInReadingAsync(Eleni, Languages.English);
        (int athens, string giorgosId) = factory.Query(db => (db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id, db.Users.Single(u => u.Email == Giorgos).Id));
        string books = await TextAsync(await eleni.GetAsync($"/admin/{athens}/payments/students/{giorgosId}"));
        Assert.Contains($"Year 1 – Acting (bundle), {DisplayNames.MonthName(month, TestCulture.English)}", books);
    }

    // The check can fail: with the typed names allowed, an untranslated role badge and a fee in stored English are found.
    [Fact]
    public void TheCheck_StillFindsOurEnglish_AmongTypedNames()
    {
        string[] typed = Typed();
        Assert.DoesNotContain("Admin", typed);
        Assert.Equal(["Admin"], GreekAccountPagesTests.EnglishWords("<label>Admin</label>", typed));
        Assert.Equal(["Admin"], GreekAccountPagesTests.EnglishWords("<p>Eleni Papadopoulou <span class=\"role-badge\">Admin</span></p>", typed));
        Assert.Equal(["bundle", "December"],
            GreekAccountPagesTests.EnglishWords("<strong>Year 1 – Acting (bundle), December 2026</strong>", typed));
        Assert.Empty(GreekAccountPagesTests.EnglishWords("<strong>Year 1 – Acting (πακέτο μαθημάτων), Δεκέμβριος 2026</strong>", typed));
    }
}
