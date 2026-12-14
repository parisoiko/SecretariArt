using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text.RegularExpressions;
using SecretariArt.Models;

namespace SecretariArt.Tests.Integration;

// Greek step 5: the timetable and payment pages as an admin reads them in Greek (Eleni at Athens Drama School, as
// seeded), and the platform admin's organisation pages, as they open and as they answer: a clash refused and a class
// saved with a note, a draft generated with a reason for what it couldn't place, prices refused box by box, a payment
// refused and recorded, refused forms of every kind.
// "No English left" (GreekAccountPagesTests' check, whole words) allows what the schools and people typed, read from the
// database, and text marked lang="en" (the bell's notices from before step 6). This class has its own database (a class fixture per test class), so saving here touches no other test.
public class GreekTimetablePaymentPagesTests(GreekTimetablePaymentPagesTests.App factory) : IClassFixture<GreekTimetablePaymentPagesTests.App>
{
    public sealed class App : SecretariArtFactory
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            // A platform admin whose name opens no English word ("Platform Admin" would hide an untranslated "Admin").
            builder.UseSetting("PlatformAdmin:FirstName", "Platon");
            builder.UseSetting("PlatformAdmin:LastName", "Kostopoulos");
            builder.UseSetting("Generation:TimeLimitSeconds", "5");
        }
    }

    private const string Eleni = "eleni@demo.secretariart.app";           // admin, Athens
    private const string Eleftheria = "eleftheria@demo.secretariart.app"; // student, Athens, last month's fee overdue
    private const string Platform = "platform@demo.secretariart.app";
    private const string Sofia = "sofia@demo.secretariart.app";           // her organisation request waits

    private async Task<HttpClient> BrowserAsync(string email, string culture = "el-GR")
    {
        HttpClient browser = factory.CreateBrowser();
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
        // The language pressed on Sign in too: Eleni's account has English chosen (demo, Greek step 8).
        await browser.SignInReadingAsync(email, culture == "el-GR" ? Languages.Greek : Languages.English);
        return browser;
    }

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);

    private string UserId(string email) => factory.Query(db => db.Users.Single(u => u.Email == email).Id);

    // What the schools and people typed, shown as typed in every language: names of every kind, what a school wrote
    // about its rooms and courses, its discounts, one-off charges, waivers and references, and people by their whole
    // name (the platform pages list every requester), the school's own people by their first name and initials too.
    private string[] Typed(string? viewer = null) => factory.Query(db =>
    {
        // Whoever is signed in sees their own first name and initials in the account menu.
        var me = db.Users.Where(u => u.Email == viewer).AsEnumerable().SelectMany(u => new[] { u.FirstName, u.Initials });
        int athens = db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id;
        var members = db.Users.Where(u => db.Memberships.Any(m => m.UserId == u.Id && m.OrganizationId == athens)).AsEnumerable().ToList();
        IEnumerable<string?> words =
        [
            .. db.Organizations.Select(o => o.Name), .. db.Organizations.Select(o => o.City), .. db.Organizations.Select(o => o.RejectionReason),
            .. db.Courses.Select(c => c.Name), .. db.Bundles.Select(b => b.Name), .. db.CourseGroups.Select(g => g.Name),
            .. db.Classrooms.Select(c => c.Name), .. db.Classrooms.Select(c => c.Notes), .. db.Memberships.Select(m => m.RejectionReason),
            .. db.Discounts.Select(d => d.Name), .. db.StudentDiscounts.Select(d => d.Reason), .. db.Charges.Select(c => c.DiscountNote),
            .. db.Charges.Where(c => c.Kind == ChargeKind.Other).Select(c => c.Description), .. db.Charges.Select(c => c.CancelReason),
            .. db.Payments.Select(p => p.Reference),
            .. db.Users.AsEnumerable().Select(u => u.FullName),
            .. members.SelectMany(u => new[] { u.FirstName, u.Initials }), .. me,
        ];
        return words.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w!).Distinct().ToArray();
    });

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    // A field's own message, as the page shows it under the field (FieldMessage or an island's FieldError).
    private static string MessageOf(string html, string id) =>
        Text(Regex.Match(html, $@"id=""{Regex.Escape(id)}""[^>]*>([^<]*)<").Groups[1].Value).Trim();

    // The page's words without markup, spaces made plain (Greek money has a no-break space before €).
    private static string Words(string html) =>
        Regex.Replace(Text(Regex.Replace(html, "<[^>]+>", " ")).Replace(' ', ' '), @"\s+", " ");

    private sealed class Reader(HttpClient browser)
    {
        public List<(string What, string Html)> Pages { get; } = [];

        public async Task<string> Get(string what, string url)
        {
            HttpResponseMessage response = await browser.GetAsync(url);
            Assert.True(response.IsSuccessStatusCode, $"{what}: {response.StatusCode}");
            string html = await response.Content.ReadAsStringAsync();
            Pages.Add((what, html));
            return html;
        }

        public async Task<string> Post(string what, string page, IEnumerable<KeyValuePair<string, string>> fields, string? action = null)
        {
            HttpResponseMessage response = await browser.SubmitFormPairsAsync(page, action ?? page, fields);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{what}: {response.StatusCode}");
            string html = await response.Content.ReadAsStringAsync();
            Pages.Add((what, html));
            return html;
        }
    }

    private void AssertNoEnglishLeft(IReadOnlyList<(string What, string Html)> pages, int atLeast, string? viewer = null)
    {
        string[] typed = Typed(viewer);
        var problems = pages
            .Select(p => (p.What, Lang: Regex.Match(p.Html, "<html lang=\"([^\"]*)\"").Groups[1].Value,
                Words: GreekAccountPagesTests.EnglishWords(p.Html, typed)))
            .Where(p => p.Lang != "el-GR" || p.Words.Count > 0)
            .Select(p => $"{p.What} ({p.Lang}): {string.Join(", ", p.Words)}")
            .ToList();
        Assert.True(problems.Count == 0, "English left on Greek pages:\n" + string.Join("\n", problems));
        Assert.True(pages.Count >= atLeast, $"Only {pages.Count} pages read.");
    }

    private static KeyValuePair<string, string> F(string name, string value) => new(name, value);

    [Fact]
    public async Task TheTimetablePages_InGreek_HaveNoEnglishLeft_AClashIsRefused_AndANoteSaved()
    {
        int athens = Athens;
        string root = $"/admin/{athens}/schedule";
        (int actingA, int historyA, int voiceB, int mainStage, int seminar, int session) = factory.Query(db => (
            db.CourseGroups.Single(g => g.OrganizationId == athens && g.Course!.Name == "Acting I" && g.Name == "A").Id,
            db.CourseGroups.Single(g => g.OrganizationId == athens && g.Course!.Name == "Theatre history" && g.Name == "A").Id,
            db.CourseGroups.Single(g => g.OrganizationId == athens && g.Course!.Name == "Voice and speech" && g.Name == "B").Id,
            db.Classrooms.Single(c => c.OrganizationId == athens && c.Name == "Main stage").Id,
            db.Classrooms.Single(c => c.OrganizationId == athens && c.Name == "Seminar room").Id,
            db.ClassSessions.First(s => s.OrganizationId == athens && s.Group!.Course!.Name == "Acting I").Id));
        var reader = new Reader(await BrowserAsync(Eleni));

        string schedule = Text(await reader.Get("Schedule", root));
        Assert.Contains("Νέα ώρα μαθήματος", schedule);
        await reader.Get("Schedule: suggestions", $"{root}?suggest={voiceB}#suggestions");
        await reader.Get("Schedule: one room", $"{root}?roomId={seminar}");
        await reader.Get("Schedule: one teacher", $"{root}?teacherId={UserId("petros@demo.secretariart.app")}");
        string edit = Text(await reader.Get("One class", $"{root}/{session}/edit"));
        Assert.Contains("data-confirm=\"Να βγει από το ωρολόγιο πρόγραμμα η ώρα μαθήματος Acting I · τμήμα A,", edit);

        // A clash: refused, the reasons above the form, in Greek.
        string clash = Text(await reader.Post("Add: a clash", root,
            [F("_handler", "add-class"), F("Input.GroupId", actingA.ToString()), F("Input.Day", "Monday"), F("Input.Starts", "10:00"),
             F("Input.ClassroomId", mainStage.ToString())]));
        Assert.Contains("Η αίθουσα Main stage είναι κατειλημμένη: Acting I (τμήμα A), Δευτέρα 10:00–13:00.", clash);
        Assert.Contains("Το τμήμα A του μαθήματος Acting I έχει ήδη ώρα μαθήματος εκείνη την ώρα.", clash);
        // Nothing chosen: each field's own message.
        string empty = await reader.Post("Add: nothing chosen", root, [F("_handler", "add-class")]);
        Assert.Equal("Επιλέξτε τμήμα.", MessageOf(empty, "add-class-group-error"));
        Assert.Equal("Επιλέξτε ημέρα.", MessageOf(empty, "add-class-day-error"));
        Assert.Equal("Γράψτε την ώρα έναρξης.", MessageOf(empty, "add-class-starts-error"));
        Assert.Equal("Επιλέξτε αίθουσα.", MessageOf(empty, "add-class-room-error"));
        // Only warnings: saved, with the note in Greek on the page it comes back to.
        int before = factory.Query(db => db.ClassSessions.Count());
        string noted = Words(await reader.Post("Add: saved with a note", root,
            [F("_handler", "add-class"), F("Input.GroupId", historyA.ToString()), F("Input.Day", "Friday"), F("Input.Starts", "14:00"),
             F("Input.ClassroomId", seminar.ToString())]));
        Assert.Equal(before + 1, factory.Query(db => db.ClassSessions.Count()));
        Assert.Contains("Προστέθηκε: Theatre history (τμήμα A), Παρασκευή 14:00–15:30, στην αίθουσα Seminar room. Σημείωση:", noted);
        Assert.Contains("Το τμήμα A έχει ήδη όσες ώρες μαθήματος χρειάζεται την εβδομάδα (1 ώρα μαθήματος).", noted);
        // The class now has its note on the timetable, worded again for the page.
        Assert.Contains("Χρειάζεται προσοχή", noted);

        // ---- Generate, with a course no room suits, so the draft has a reason to give ----
        factory.Query(db =>
        {
            var sculpture = new Course { OrganizationId = athens, Name = "Sculpture", SessionMinutes = 90, SessionsPerWeek = 1, RequiredFeatures = RoomFeatures.Easels };
            db.CourseGroups.Add(new CourseGroup { OrganizationId = athens, Course = sculpture, Name = "A", Capacity = 8 });
            return db.SaveChanges();
        });
        string generate = Text(await reader.Get("Generate", $"{root}/generate"));
        Assert.Contains("data-working=\"Γίνεται ο υπολογισμός…\"", generate);
        string draft = Words(await reader.Post("Generate: a draft", $"{root}/generate", [F("_handler", "generate"), F("Mode", "FillGaps")]));
        Assert.Contains("Το πρόχειρο είναι έτοιμο σε", draft);
        Assert.Contains("Καμία αίθουσα δεν έχει τα εξής, που χρειάζεται το μάθημα Sculpture: καβαλέτα.", draft);
        // The same draft for an admin reading English: the same reason, in English.
        string english = Words(await (await BrowserAsync(Eleni, "en-GB")).GetStringAsync($"{root}/draft"));
        Assert.Contains("No classroom has easels, which Sculpture needs.", english);
        await reader.Get("Draft", $"{root}/draft");
        // A stored reason that can't be read back says how to find out, never nothing.
        factory.Query(db => db.DraftGaps.Where(g => g.Wording != null).ExecuteUpdate(s => s.SetProperty(g => g.Wording, "{\"Key\":\"Gap.Gone\"}")));
        Assert.Contains("Δημιουργήστε ξανά το πρόχειρο για να δείτε τον λόγο.", Words(await reader.Get("Draft: an unreadable reason", $"{root}/draft")));

        AssertNoEnglishLeft(reader.Pages, 11);
    }

    [Fact]
    public async Task ThePaymentPages_InGreek_HaveNoEnglishLeft_EvenWhenRefusing()
    {
        int athens = Athens;
        string root = $"/admin/{athens}/payments";
        string eleftheria = UserId(Eleftheria);
        int overdue = factory.Query(db => db.Charges.First(c => c.OrganizationId == athens && c.StudentId == eleftheria && c.CancelledAt == null &&
                                                                c.Payments.Count == 0 && c.Kind == ChargeKind.Bundle).Id);
        var reader = new Reader(await BrowserAsync(Eleni));

        // ---- The books ----
        string books = Words(await reader.Get("Books", root));
        Assert.Contains("Ληξιπρόθεσμα", books);
        await reader.Get("Books: students", $"{root}?view=students");
        await reader.Get("Books: overdue", $"{root}?filter=Overdue");
        await reader.Get("Books: nothing matches", $"{root}?filter=All&search=ζζζ");
        // The search finds a fee by its month in either language.
        string greekMonth = await reader.Get("Books: a Greek month", $"{root}?filter=All&search={Uri.EscapeDataString(DisplayNames.MonthName(DateOnly.FromDateTime(factory.UtcNow), TestCulture.Greek))}");
        string englishMonth = await reader.Get("Books: an English month", $"{root}?filter=All&search={Uri.EscapeDataString(DisplayNames.MonthName(DateOnly.FromDateTime(factory.UtcNow)))}");
        int Rows(string html) => Regex.Matches(Text(html), "<td data-label=\"Σπουδαστής\"").Count;
        Assert.True(Rows(greekMonth) > 0);
        Assert.Equal(Rows(greekMonth), Rows(englishMonth));

        await reader.Get("Check-ins", $"{root}/check-ins");

        // ---- Prices: one bad box, one box out of range; each says so under itself ----
        string pricesPage = await reader.Get("Prices", $"{root}/prices");
        // QA L9: the boxes are filled with the page's decimal mark.
        Assert.Matches(@"value=""\d+,\d\d""", pricesPage);
        Assert.DoesNotMatch(@"value=""\d+\.\d\d""", pricesPage);
        var courses = factory.Query(db => db.Courses.Where(c => c.OrganizationId == athens).OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Pricing, c.Price }).ToList());
        var bundles = factory.Query(db => db.Bundles.Where(b => b.OrganizationId == athens).OrderBy(b => b.Name).Select(b => new { b.Id, b.MonthlyPrice }).ToList());
        var fields = new List<KeyValuePair<string, string>> { F("_handler", "prices") };
        for (int i = 0; i < courses.Count; i++)
        {
            string price = i == 0 ? "αβγ" : i == 1 ? "-5" : courses[i].Price.ToString(System.Globalization.CultureInfo.InvariantCulture);
            fields.AddRange([F($"Input.Courses[{i}].Id", courses[i].Id.ToString()), F($"Input.Courses[{i}].Pricing", (i < 2 ? CoursePricing.Monthly : courses[i].Pricing).ToString()),
                F($"Input.Courses[{i}].Price", price)]);
        }
        for (int i = 0; i < bundles.Count; i++)
        {
            fields.AddRange([F($"Input.Bundles[{i}].Id", bundles[i].Id.ToString()), F($"Input.Bundles[{i}].MonthlyPrice", "1.250")]);
        }
        string prices = await reader.Post("Prices: bad boxes", $"{root}/prices", fields);
        Assert.Equal("Το «αβγ» δεν είναι ποσό. Γράψτε το όπως 45 ή 12,50.", MessageOf(prices, "price-0-error"));
        Assert.Equal("Η τιμή δεν μπορεί να είναι αρνητική.", MessageOf(prices, "price-1-error"));
        Assert.Equal("Το «1.250» μπορεί να σημαίνει 1250 ή 1,25. Γράψτε αυτό που εννοείτε, χωρίς διαχωριστικό χιλιάδων.", MessageOf(prices, "bundle-price-0-error"));
        Assert.Equal("", MessageOf(prices, "price-2-error"));

        // ---- Settings and discounts ----
        await reader.Get("Settings", $"{root}/settings");
        string settings = await reader.Post("Settings: no due day", $"{root}/settings",
            [F("_handler", "settings"), F("Input.DueDay", ""), F("Input.ReminderDays", "40"), F("Input.CancelHours", "4")]);
        Assert.Equal("Γράψτε την ημέρα του μήνα.", MessageOf(settings, "due-day-error"));
        Assert.Equal("Γράψτε από 0 έως 30 ημέρες.", MessageOf(settings, "reminder-days-error"));
        string taken = await reader.Post("Discount: name taken", $"{root}/settings", [F("_handler", "discount"), F("NewDiscount.Name", "siblings"), F("NewDiscount.Percent", "10")]);
        Assert.Equal("Υπάρχει ήδη έκπτωση με το όνομα Siblings.", MessageOf(taken, "discount-name-error"));
        string percent = await reader.Post("Discount: a percentage that isn't one", $"{root}/settings", [F("_handler", "discount"), F("NewDiscount.Name", "Υποτροφία"), F("NewDiscount.Percent", "πολύ")]);
        Assert.Equal("Γράψτε το ποσοστό ως αριθμό, π.χ. 25 ή 12,5.", MessageOf(percent, "discount-percent-error"));

        // ---- A student's page: refused forms, then a payment refused and one recorded ----
        string student = $"{root}/students/{eleftheria}";
        string studentHtml = await reader.Get("A student", student);
        Assert.Matches(@"value=""\d+,\d\d""", studentHtml);
        Assert.DoesNotMatch(@"value=""\d+\.\d\d""", studentHtml);
        string page = Text(studentHtml);
        Assert.Contains("Καταχώριση πληρωμής", page);
        string charge = await reader.Post("Charge: empty", student, [F("_handler", "charge"), F("NewCharge.Description", ""), F("NewCharge.Amount", ""), F("NewCharge.DueOn", "")]);
        Assert.Equal("Γράψτε για ποιο πράγμα είναι η χρέωση.", MessageOf(charge, "charge-description-error"));
        Assert.Equal("Γράψτε το ποσό.", MessageOf(charge, "charge-amount-error"));
        string discount = await reader.Post("Discount: one-off without a reason", student,
            [F("_handler", "discount"), F("GiveDiscount.Kind", "custom"), F("GiveDiscount.Percent", "10"), F("GiveDiscount.Reason", ""), F("GiveDiscount.Scope", "all")]);
        Assert.Equal("Γράψτε τον λόγο αυτής της έκπτωσης.", MessageOf(discount, "discount-reason-error"));

        string pay = $"{root}/charges/{overdue}/payments";
        string unclear = await reader.Post("Payment: an unclear amount", student,
            [F("Amount", "1.250"), F("PaidOn", DateOnly.FromDateTime(factory.UtcNow).ToString("yyyy-MM-dd")), F("Method", "Cash"), F("Reference", "")], pay);
        Assert.Equal("Το «1.250» μπορεί να σημαίνει 1250 ή 1,25. Γράψτε αυτό που εννοείτε, χωρίς διαχωριστικό χιλιάδων.", MessageOf(unclear, $"pay-{overdue}-amount-error"));
        string waive = await reader.Post("Waive: no reason", student, [F("Reason", "")], $"{root}/charges/{overdue}/waive");
        Assert.Equal("Γράψτε την αιτιολογία της απαλλαγής: τη βλέπει το άτομο.", MessageOf(waive, $"reason-{overdue}-error"));
        string recorded = Words(await reader.Post("Payment: recorded", student,
            [F("Amount", "10,50"), F("PaidOn", DateOnly.FromDateTime(factory.UtcNow).ToString("yyyy-MM-dd")), F("Method", "Card"), F("Reference", "Α-17")], pay));
        Assert.Contains("Καταχωρίστηκε πληρωμή 10,50 € (Eleftheria", recorded);
        Assert.Contains("10,50 € στις", recorded);
        Assert.Contains(", κάρτα, αρ. αναφοράς Α-17", recorded);

        AssertNoEnglishLeft(reader.Pages, 19);
    }

    [Fact]
    public async Task ThePlatformPages_InGreek_HaveNoEnglishLeft_AndAFlaggedNameIsExplained()
    {
        string sofia = UserId(Sofia);
        int flagged = factory.Query(db =>
        {
            var organization = new Organization
            {
                Name = "SecretariArt Help", City = "Larissa", ContactEmail = "help@test.example", Type = OrganizationType.Other,
                Status = OrganizationStatus.Pending, RequestedById = sofia, RequestedAt = DateTime.UtcNow,
            };
            db.Organizations.Add(organization);
            db.SaveChanges();
            return organization.Id;
        });
        int sofias = factory.Query(db => db.Organizations.First(o => o.RequestedById == sofia && o.Status == OrganizationStatus.Pending && o.Id != flagged).Id);
        var reader = new Reader(await BrowserAsync(Platform));

        string waiting = Text(await reader.Get("Waiting", "/platform/organizations"));
        Assert.Contains("Ελέγξτε αυτό το όνομα: περιέχει τη λέξη SecretariArt. Τα email του θα έρχονταν από «<span>SecretariArt Help</span> μέσω SecretariArt»",
            waiting);
        await reader.Get("All", "/platform/organizations/all");
        await reader.Get("All: waiting", "/platform/organizations/all?status=Pending");
        await reader.Get("All: rejected", "/platform/organizations/all?status=Rejected");
        string reject = Text(await reader.Get("Reject", $"/platform/organizations/{sofias}/reject"));
        Assert.Matches("<h1>Απόρριψη του αιτήματος για τον οργανισμό [^<]+</h1>", reject);
        string noReason = await reader.Post("Reject: no reason", $"/platform/organizations/{sofias}/reject", [F("_handler", "reject"), F("Input.Reason", "")]);
        Assert.Equal("Γράψτε μια αιτιολογία, για να ξέρει το άτομο τον λόγο.", MessageOf(noReason, "reason-error"));
        string gone = Words(await reader.Post("Approve: no such request", "/platform/organizations", [F("_handler", "approve"), F("ApproveId", "999999")]));
        Assert.Contains("Δεν βρήκαμε αυτό το αίτημα.", gone);

        AssertNoEnglishLeft(reader.Pages, 7, Platform);
    }
}
