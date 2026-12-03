using System.Net;
using System.Text.RegularExpressions;
using SecretariArt.Models;
using SecretariArt.Services;
using static SecretariArt.Tests.Integration.FieldErrorAssertions;

namespace SecretariArt.Tests.Integration;

// Milestone 4 through the real pages: the admin's books, recording a payment, prices, a student's Payments page,
// and checking in to a per-class course (Patras' Contemporary) as a student and a teacher.
[Collection(IntegrationTests.Name)]
public class PaymentFlowTests(SecretariArtFactory factory)
{
    private const string Eleni = "eleni@demo.secretariart.app";     // admin, Athens
    private const string Nikos = "nikos@demo.secretariart.app";     // admin, Patras
    private const string Dimitra = "dimitra@demo.secretariart.app"; // teacher Athens, student Patras
    private const string Elena = "elena@demo.secretariart.app";     // teacher Patras (Contemporary)
    private const string Giorgos = "giorgos@demo.secretariart.app"; // student Athens, Year 1

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
    private int Patras => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "PATRAS26").Id);
    private static DateOnly Today => TimeProvider.System.SchoolToday();
    private static DateOnly LastMonth => Today.FirstOfMonth().AddMonths(-1);

    private async Task<HttpClient> SignedInAsync(string email)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInAsync(email);
        return browser;
    }

    private static async Task<string> PageAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    [Fact]
    public async Task TheBooks_ShowLastMonthsOverdueFee_AndOpeningThemBillsThisMonth()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string overdue = WebUtility.HtmlDecode(await admin.GetStringAsync($"/admin/{Athens}/payments?filter=Overdue"));
        Assert.Contains("Eleftheria Kanellou", overdue);
        Assert.Contains($"Year 1 – Acting (bundle), {DisplayNames.MonthName(LastMonth)}", overdue);
        Assert.Contains("Overdue since", overdue);

        // This month's bundle fee exists now, with Maria's scholarship taken off.
        string maria = factory.Query(db => db.Users.Single(u => u.Email == "maria@demo.secretariart.app").Id);
        string month = Today.FirstOfMonth().ToString("yyyy-MM");
        Assert.Equal(90m, factory.Query(db => db.Charges.Single(c => c.StudentId == maria && c.Key!.EndsWith(month)).Amount));

        HttpClient student = await SignedInAsync(Giorgos);
        string mine = WebUtility.HtmlDecode(await student.GetStringAsync("/payments"));
        Assert.Contains("Athens Drama School", mine);
        Assert.Contains($"Year 1 – Acting (bundle), {DisplayNames.MonthName(Today.FirstOfMonth())}", mine);
        Assert.Contains("Paid and waived", mine); // last month's, paid in cash
    }

    // A screen reader's list of buttons tells the rows apart (QA, B17): monthly fees share a description, so the Books'
    // "Record payment" names the student too; a student's charge cards name their charge.
    [Fact]
    public async Task ChargeButtons_HaveDistinctNames()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string books = WebUtility.HtmlDecode(await admin.GetStringAsync($"/admin/{Athens}/payments?filter=open"));
        var record = Regex.Matches(books, @"aria-label=""(Record payment for [^""]+)""").Select(m => m.Groups[1].Value).ToList();
        Assert.True(record.Count > 1);
        Assert.Equal(record.Count, record.Distinct().Count());
        Assert.Contains(record, r => r.EndsWith(", Eleftheria Kanellou"));

        string eleftheria = factory.Query(db => db.Users.Single(u => u.Email == "eleftheria@demo.secretariart.app").Id);
        string card = WebUtility.HtmlDecode(await admin.GetStringAsync($"/admin/{Athens}/payments/students/{eleftheria}"));
        var labels = Regex.Matches(card, @"<summary[^>]*aria-label=""([^""]+)""").Select(m => m.Groups[1].Value).ToList();
        Assert.Contains(labels, l => l.StartsWith("Record payment for Year 1 – Acting (bundle), "));
        Assert.Contains(labels, l => l.StartsWith("Change Year 1 – Acting (bundle), "));
        Assert.Contains(labels, l => l.StartsWith("Waive Year 1 – Acting (bundle), "));
        Assert.Equal(labels.Count, labels.Distinct().Count());
    }

    [Fact]
    public async Task AnAdmin_RecordsAPayment_AndTheStudentIsTold()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string christos = factory.Query(db => db.Users.Single(u => u.Email == "christos@demo.secretariart.app").Id);
        string page = $"/admin/{Athens}/payments/students/{christos}";
        Assert.Contains("Christos Mavros", WebUtility.HtmlDecode(await admin.GetStringAsync(page)));
        string month = Today.FirstOfMonth().ToString("yyyy-MM");
        int charge = factory.Query(db => db.Charges.Single(c => c.StudentId == christos && c.Key!.EndsWith(month)).Id);

        HttpResponseMessage tooMuch = await admin.SubmitFormAsync(page, $"/admin/{Athens}/payments/charges/{charge}/payments", new()
        {
            ["Amount"] = "500", ["PaidOn"] = Today.ToString("yyyy-MM-dd"), ["Method"] = nameof(PaymentMethod.Cash),
        });
        Assert.Contains("That's more than the €180.00 still owed", await PageAsync(tooMuch));

        HttpResponseMessage paid = await admin.SubmitFormAsync(page, $"/admin/{Athens}/payments/charges/{charge}/payments", new()
        {
            ["Amount"] = "180", ["PaidOn"] = Today.ToString("yyyy-MM-dd"), ["Method"] = nameof(PaymentMethod.Card), ["Reference"] = "POS 4411",
        });
        Assert.Contains("€180.00 from Christos Mavros recorded", await PageAsync(paid));
        Assert.Contains("ref. POS 4411", await PageAsync(paid));
        Assert.True(factory.Query(db => db.Notifications.Any(n => n.UserId == christos && n.Text.Contains("It's paid in full"))));
    }

    [Fact]
    public async Task APriceWithoutAnAmount_IsRefused_AndKeepsWhatWasTyped()
    {
        HttpClient admin = await SignedInAsync(Nikos);
        string prices = $"/admin/{Patras}/payments/prices";
        string page = WebUtility.HtmlDecode(await admin.GetStringAsync(prices));
        Assert.Contains("Per class attended", page);
        int ballet = factory.Query(db => db.Courses.Single(c => c.OrganizationId == Patras && c.Name == "Ballet for beginners").Id);

        HttpResponseMessage refused = await admin.SubmitFormAsync(prices, prices, new()
        {
            ["Input.Courses[0].Id"] = ballet.ToString(), ["Input.Courses[0].Pricing"] = nameof(CoursePricing.Monthly), ["Input.Courses[0].Price"] = "",
        });
        Assert.Contains("Ballet for beginners: enter the price, or choose “No price yet”.", await PageAsync(refused));
        Assert.Equal(60m, factory.Query(db => db.Courses.Single(c => c.Id == ballet).Price));
    }

    [Fact]
    public async Task Amounts_TakeADecimalComma_AndSayWhichCourseIsWrong()
    {
        HttpClient admin = await SignedInAsync(Nikos);
        string prices = $"/admin/{Patras}/payments/prices";
        int contemporary = factory.Query(db => db.Courses.Single(c => c.OrganizationId == Patras && c.Name == "Contemporary").Id);

        HttpResponseMessage wrong = await admin.SubmitFormAsync(prices, prices, new()
        {
            ["Input.Courses[0].Id"] = contemporary.ToString(), ["Input.Courses[0].Pricing"] = nameof(CoursePricing.PerClass), ["Input.Courses[0].Price"] = "1.250,00",
        });
        Assert.Contains("Contemporary: “1.250,00” isn't an amount. Write it like 45 or 12.50.", await PageAsync(wrong));
        Assert.Contains("value=\"1.250,00\"", await PageAsync(wrong)); // shown back as typed

        HttpResponseMessage unclear = await admin.SubmitFormAsync(prices, prices, new()
        {
            ["Input.Courses[0].Id"] = contemporary.ToString(), ["Input.Courses[0].Pricing"] = nameof(CoursePricing.PerClass), ["Input.Courses[0].Price"] = "1.250",
        });
        Assert.Contains("“1.250” could mean 1250 or 1.25. Write whichever you mean, with no thousands separator.", await PageAsync(unclear));

        // "15,00" is €15, the price it already has, so the shared demo data stays as it was.
        HttpResponseMessage saved = await admin.SubmitFormAsync(prices, prices, new()
        {
            ["Input.Courses[0].Id"] = contemporary.ToString(), ["Input.Courses[0].Pricing"] = nameof(CoursePricing.PerClass), ["Input.Courses[0].Price"] = "15,00",
        });
        Assert.Contains("Prices saved.", await PageAsync(saved));
        Assert.Equal(15m, factory.Query(db => db.Courses.Single(c => c.Id == contemporary).Price));
    }

    [Fact]
    public async Task ARefusedOneOffCharge_KeepsWhatWasTyped_AndNamesEveryMissingField()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string stavros = factory.Query(db => db.Users.Single(u => u.Email == "stavros@demo.secretariart.app").Id);
        string page = $"/admin/{Athens}/payments/students/{stavros}";

        HttpResponseMessage refused = await admin.SubmitFormAsync(page, page, new()
        {
            ["_handler"] = "charge", ["NewCharge.Description"] = "", ["NewCharge.Amount"] = "20,5", ["NewCharge.DueOn"] = "",
        });
        string html = await PageAsync(refused);
        Assert.Contains("Say what the charge is for.", html);
        Assert.Contains("Enter the due date.", html);
        Assert.Contains("value=\"20,5\"", html);

        // An amount that isn't one: the message is the amount's, under it and linked to it (B14), not above the form.
        HttpResponseMessage notAmount = await admin.SubmitFormAsync(page, page, new()
        {
            ["_handler"] = "charge", ["NewCharge.Description"] = "Books", ["NewCharge.Amount"] = "abc", ["NewCharge.DueOn"] = "2027-01-15",
        });
        html = await PageAsync(notAmount);
        AssertErrorsLinked(html, new Dictionary<string, string> { ["charge-amount"] = "Enter the amount as a number" });
        Assert.Contains("value=\"abc\"", html);
        Assert.False(factory.Query(db => db.Charges.Any(c => c.StudentId == stavros && c.Kind == ChargeKind.Other)));
    }

    [Fact]
    public async Task AOneOffDiscount_WithAPercentageThatIsntOne_IsRefusedUnderThePercentage()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string stavros = factory.Query(db => db.Users.Single(u => u.Email == "stavros@demo.secretariart.app").Id);
        string page = $"/admin/{Athens}/payments/students/{stavros}";
        int before = factory.Query(db => db.StudentDiscounts.Count(d => d.StudentId == stavros));

        HttpResponseMessage refused = await admin.SubmitFormAsync(page, page, new()
        {
            ["_handler"] = "discount", ["GiveDiscount.Kind"] = "custom", ["GiveDiscount.Percent"] = "abc", ["GiveDiscount.Reason"] = "Teacher's child", ["GiveDiscount.Scope"] = "all",
        });
        string html = await PageAsync(refused);
        // Rendered by the island (DiscountFields) from the page's messages: the % box, shown, invalid and linked (B14).
        AssertErrorsLinked(html, new Dictionary<string, string> { ["discount-percent"] = "Enter the percentage as a number" });
        Assert.DoesNotMatch(@"<div class=""col-4 custom-only""[^>]*hidden", html);
        Assert.Equal(before, factory.Query(db => db.StudentDiscounts.Count(d => d.StudentId == stavros)));
    }

    [Fact]
    public async Task AfterARefusedForm_RecordingAPaymentComesBackToTheStudentsPage()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string ioanna = factory.Query(db => db.Users.Single(u => u.Email == "ioanna@demo.secretariart.app").Id);
        string page = $"/admin/{Athens}/payments/students/{ioanna}";

        HttpResponseMessage refused = await admin.SubmitFormAsync(page, page, new()
        {
            ["_handler"] = "discount", ["GiveDiscount.Kind"] = "custom", ["GiveDiscount.Percent"] = "15", ["GiveDiscount.Reason"] = "   ", ["GiveDiscount.Scope"] = "all",
        });

        string html = await PageAsync(refused);
        Assert.Contains("Choose a discount, or enter a percentage (1–100) and the reason for it.", html);
        // QA B12: "One-off…" is still chosen, written by the server (selected), not left to a script. B11: the form posts
        // to its own section, so the page comes back there.
        Assert.Contains("<option value=\"custom\" selected", html);
        // Step 21: the fields are a WebAssembly island, which gets what was posted (so it keeps "One-off…" once it runs),
        // and the first paint shows % and Reason, required, with what was typed.
        Assert.Contains("DiscountFields", html);
        Assert.Contains("\"custom\"", IslandParameters(html)); // Kind: values in order, names in "parameterDefinitions"
        Assert.DoesNotMatch(@"<div class=""col-4 custom-only""[^>]*\bhidden\b", html);
        Assert.Matches(@"<input(?=[^>]*id=""discount-percent"")(?=[^>]*value=""15"")(?=[^>]*\brequired\b)[^>]*>", html);
        Assert.Contains($"action=\"admin/{Athens}/payments/students/{ioanna}#discounts\"", html);
        Assert.Contains($"name=\"ReturnUrl\" value=\"{page}#charge-", html);
    }

    [Fact]
    public async Task AStudent_ChecksInToAPerClassCourse_AndIsBilledForLastMonthsClasses()
    {
        HttpClient dancer = await SignedInAsync(Dimitra);
        string tab = WebUtility.HtmlDecode(await dancer.GetStringAsync("/schedule?tab=book"));
        Assert.Contains("Check in to classes", tab);
        Assert.Contains("Contemporary", tab);
        Assert.Contains("You're checked in.", tab); // the demo check-in for next week
        Assert.Contains("Free cancellation until", tab);
        // Every row's button names its class and date, for a screen reader's list of buttons (QA, B17).
        int checkIns = Regex.Matches(tab, ">Check in</button>").Count;
        Assert.True(checkIns > 1);
        Assert.Equal(checkIns, Regex.Matches(tab, @"aria-label=""Check in to Contemporary, \w{3} \d{1,2} \w{3} \d\d:\d\d"">Check in</button>").Count);
        Assert.Matches(@"aria-label=""Cancel your check-in to Contemporary, \w{3} \d{1,2} \w{3} \d\d:\d\d"">Cancel</button>", tab);

        int session = factory.Query(db => db.ClassSessions.Single(s => s.OrganizationId == Patras && s.Group!.Course!.Name == "Contemporary").Id);
        DateOnly booked = factory.Query(db => db.Bookings.Where(b => b.SessionId == session && b.Date > Today).Min(b => b.Date));
        HttpResponseMessage response = await dancer.SubmitFormAsync("/schedule?tab=book", "/schedule?tab=book", new()
        {
            ["_handler"] = "book", ["Book"] = $"{session}|{booked.AddDays(7):yyyy-MM-dd}",
        });
        Assert.Contains("You're checked in to Contemporary", await PageAsync(response));

        // Last month: one class attended, one missed without cancelling. Patras bills no-shows: both count.
        string payments = WebUtility.HtmlDecode(await dancer.GetStringAsync("/payments"));
        Assert.Contains($"Contemporary, {DisplayNames.MonthName(LastMonth)}: 2 classes × €15.00", payments);
        Assert.Contains("Patras Dance Studio", payments);

        HttpClient teacher = await SignedInAsync(Elena);
        string coming = WebUtility.HtmlDecode(await teacher.GetStringAsync("/schedule?tab=check-ins"));
        Assert.Contains("Who's coming", coming);
        Assert.Contains("of 12 checked in", coming);
    }

    [Fact]
    public async Task AnAdmin_SeesSettingsCheckInsAndAClassesList()
    {
        HttpClient admin = await SignedInAsync(Nikos);
        string settings = WebUtility.HtmlDecode(await admin.GetStringAsync($"/admin/{Patras}/payments/settings"));
        Assert.Contains("Bill students who check in but don't come", settings);
        // Ticked: Blazor writes a bare "checked" attribute (MVC wrote checked="checked").
        Assert.Matches(@"<input(?=[^>]*id=""bill-no-shows"")(?=[^>]*\bchecked\b)[^>]*>", settings);

        string checkIns = WebUtility.HtmlDecode(await admin.GetStringAsync($"/admin/{Patras}/payments/check-ins"));
        Assert.Contains("Contemporary", checkIns);

        int session = factory.Query(db => db.ClassSessions.Single(s => s.OrganizationId == Patras && s.Group!.Course!.Name == "Contemporary").Id);
        DateOnly booked = factory.Query(db => db.Bookings.Where(b => b.SessionId == session && b.Date > Today).Min(b => b.Date));
        string roster = WebUtility.HtmlDecode(await admin.GetStringAsync($"/admin/{Patras}/payments/check-ins/{session}/{booked:yyyy-MM-dd}"));
        Assert.Contains("Dimitra", roster);
        Assert.Contains("Once the class has started", roster);

        HttpClient teacher = await SignedInAsync(Elena);
        Assert.Contains("Dimitra", WebUtility.HtmlDecode(await teacher.GetStringAsync($"/schedule/check-ins/{Patras}/{session}/{booked:yyyy-MM-dd}")));
        Assert.Equal(HttpStatusCode.NotFound, (await teacher.GetAsync($"/schedule/check-ins/{Athens}/{session}/{booked:yyyy-MM-dd}")).StatusCode);
    }

    [Fact]
    public async Task TheBooks_AreForAdminsOfThatOrganisationOnly()
    {
        HttpClient student = await SignedInAsync(Giorgos);
        HttpResponseMessage response = await student.GetAsync($"/admin/{Athens}/payments");
        Assert.Contains("/account/access-denied", response.RequestMessage!.RequestUri!.ToString());

        HttpClient otherAdmin = await SignedInAsync(Nikos);
        Assert.Contains("/account/access-denied",
            (await otherAdmin.GetAsync($"/admin/{Athens}/payments/settings")).RequestMessage!.RequestUri!.ToString());
    }

    // Step 15: "Record payment" is a plain endpoint (Extensions/PaymentEndpoints.cs) behind forms on the books and the
    // student's page. It goes back to the page it came from, only inside the site; it refuses a post without the form's
    // token itself; and it never reaches another school's charge. Nothing here is saved, so the demo data stays.
    [Fact]
    public async Task RecordingAPayment_ComesBackToTheBooks_NeedsTheToken_AndStaysInTheOrganisation()
    {
        int athens = Athens, patras = Patras;
        string eleftheria = factory.Query(db => db.Users.Single(u => u.Email == "eleftheria@demo.secretariart.app").Id);
        int charge = factory.Query(db => db.Charges.Where(c => c.StudentId == eleftheria && c.OrganizationId == athens)
            .OrderBy(c => c.DueOn).First().Id);
        string books = $"/admin/{athens}/payments?filter=Overdue";
        string endpoint = $"/admin/{athens}/payments/charges/{charge}/payments";
        int payments = factory.Query(db => db.Payments.Count());

        HttpClient admin = await SignedInAsync(Eleni);
        // The books' own form: an amount that isn't one, and back to the books with their filter.
        HttpResponseMessage unreadable = await admin.SubmitFormAsync(books, endpoint, new()
        {
            ["Amount"] = "12,50,0", ["PaidOn"] = Today.ToString("yyyy-MM-dd"), ["Method"] = nameof(PaymentMethod.Cash), ["ReturnUrl"] = books,
        });
        Assert.Contains("Enter the amount as a number, e.g. 12.50.", await PageAsync(unreadable));
        Assert.Equal(books, unreadable.RequestMessage!.RequestUri!.PathAndQuery);

        // A returnUrl to another site is ignored: back to the student's page instead.
        HttpResponseMessage elsewhere = await admin.SubmitFormAsync(books, endpoint, new()
        {
            ["Amount"] = "1.250", ["PaidOn"] = Today.ToString("yyyy-MM-dd"), ["Method"] = nameof(PaymentMethod.Cash), ["ReturnUrl"] = "//evil.example/",
        });
        Assert.Contains("“1.250” could mean 1250 or 1.25.", await PageAsync(elsewhere));
        Assert.Equal($"/admin/{athens}/payments/students/{eleftheria}", elsewhere.RequestMessage!.RequestUri!.AbsolutePath);

        // Without the form's token: refused before anything is read.
        HttpResponseMessage tokenless = await admin.PostAsync(endpoint, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Amount"] = "1", ["PaidOn"] = Today.ToString("yyyy-MM-dd"), ["Method"] = nameof(PaymentMethod.Cash),
        }));
        Assert.Equal(HttpStatusCode.BadRequest, tokenless.StatusCode);

        HttpClient nikos = await SignedInAsync(Nikos);
        // Through his own school's address, the charge isn't there; through Athens', the policy turns him away.
        HttpResponseMessage own = await nikos.SubmitFormAsync($"/admin/{patras}/payments", $"/admin/{patras}/payments/charges/{charge}/payments", new()
        {
            ["Amount"] = "1", ["PaidOn"] = Today.ToString("yyyy-MM-dd"), ["Method"] = nameof(PaymentMethod.Cash),
        });
        Assert.Contains("That charge doesn't exist any more.", await PageAsync(own));
        Assert.Equal($"/admin/{patras}/payments", own.RequestMessage!.RequestUri!.AbsolutePath);
        HttpResponseMessage theirs = await nikos.SubmitFormAsync($"/admin/{patras}/payments", endpoint, new()
        {
            ["Amount"] = "1", ["PaidOn"] = Today.ToString("yyyy-MM-dd"), ["Method"] = nameof(PaymentMethod.Cash),
        });
        Assert.Contains("/account/access-denied", theirs.RequestMessage!.RequestUri!.ToString());
        Assert.Equal(payments, factory.Query(db => db.Payments.Count()));
    }

    [Fact]
    public async Task TheRoster_SaysWhenACheckInCantBeMarked_AndStaysOnTheClass()
    {
        int patras = Patras;
        int session = factory.Query(db => db.ClassSessions.Single(s => s.OrganizationId == patras && s.Group!.Course!.Name == "Contemporary").Id);
        DateOnly booked = factory.Query(db => db.Bookings.Where(b => b.SessionId == session && b.Date > Today).Min(b => b.Date));
        int booking = factory.Query(db => db.Bookings.First(b => b.SessionId == session && b.Date == booked).Id);
        string roster = $"/admin/{patras}/payments/check-ins/{session}/{booked:yyyy-MM-dd}";

        HttpClient admin = await SignedInAsync(Nikos);
        HttpResponseMessage early = await admin.SubmitFormAsync(roster, roster, new() { ["_handler"] = "no-show", ["NoShow"] = $"{booking}|true" });
        Assert.Contains("The class hasn't started yet", await PageAsync(early));
        Assert.Equal(roster, early.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.False(factory.Query(db => db.Bookings.Single(b => b.Id == booking).NoShow));

        HttpResponseMessage garbled = await admin.SubmitFormAsync(roster, roster, new() { ["_handler"] = "no-show", ["NoShow"] = "nonsense" });
        Assert.Contains("We couldn't find that check-in.", await PageAsync(garbled));

        // A date that isn't one is a missing page, not an error.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/admin/{patras}/payments/check-ins/{session}/not-a-date")).StatusCode);
    }

    [Fact]
    public async Task Settings_RefuseADayThatIsntInEveryMonth_AndARefusedDiscountKeepsWhatWasTyped()
    {
        int patras = Patras;
        string settings = $"/admin/{patras}/payments/settings";
        int dueDay = factory.Query(db => db.PaymentSettings.Single(s => s.OrganizationId == patras).DueDay);
        int discounts = factory.Query(db => db.Discounts.Count(d => d.OrganizationId == patras));
        HttpClient admin = await SignedInAsync(Nikos);

        HttpResponseMessage day = await admin.SubmitFormAsync(settings, settings, new()
        {
            ["_handler"] = "settings", ["Input.DueDay"] = "31", ["Input.ReminderDays"] = "3", ["Input.BillNoShows"] = "true", ["Input.CancelHours"] = "12",
        });
        string dayPage = await PageAsync(day);
        Assert.Contains("Choose a day from 1 to 28, so it exists in every month.", dayPage);
        // The field names its message, then its hint (QA, B14).
        AssertErrorsLinked(dayPage, "Choose a day from 1 to 28, so it exists in every month.");
        Assert.Matches(@"<input(?=[^>]*id=""due-day"")(?=[^>]*aria-describedby=""due-day-error due-day-help"")[^>]*>", dayPage);
        Assert.Equal(dueDay, factory.Query(db => db.PaymentSettings.Single(s => s.OrganizationId == patras).DueDay));

        // QA B13: a valid save (the same values, so the demo data stays). In the browser it failed with a 500: the first
        // render ran before the other form's model was set. SQLite loads too fast to show that, but the save is covered.
        PaymentSettings current = factory.Query(db => db.PaymentSettings.Single(s => s.OrganizationId == patras));
        HttpResponseMessage saved = await admin.SubmitFormAsync(settings, settings, new()
        {
            ["_handler"] = "settings", ["Input.DueDay"] = current.DueDay.ToString(), ["Input.ReminderDays"] = current.ReminderDays.ToString(),
            ["Input.BillNoShows"] = current.BillNoShows ? "True" : "False", ["Input.CancelHours"] = current.CancelHours.ToString(),
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Contains("Payment settings saved.", await PageAsync(saved));
        Assert.Equal(current.BillNoShows, factory.Query(db => db.PaymentSettings.Single(s => s.OrganizationId == patras).BillNoShows));

        HttpResponseMessage unclear = await admin.SubmitFormAsync(settings, settings, new()
        {
            ["_handler"] = "discount", ["NewDiscount.Name"] = "Early bird", ["NewDiscount.Percent"] = "1,250",
        });
        string html = await PageAsync(unclear);
        Assert.Contains("“1,250” could mean 1250 or 1.25.", html);
        AssertErrorsLinked(html, new Dictionary<string, string> { ["discount-percent"] = "could mean 1250 or 1.25" });
        Assert.Contains("value=\"Early bird\"", html);
        Assert.Contains("value=\"1,250\"", html);

        HttpResponseMessage missing = await admin.SubmitFormAsync(settings, settings, new()
        {
            ["_handler"] = "discount", ["NewDiscount.Name"] = "", ["NewDiscount.Percent"] = "",
        });
        Assert.Contains("Enter a name, e.g. Siblings.", await PageAsync(missing));
        Assert.Contains("Enter the percentage.", await PageAsync(missing));
        Assert.Equal(discounts, factory.Query(db => db.Discounts.Count(d => d.OrganizationId == patras)));
    }

    // Step 15b: a charge's Change and Waive post to endpoints (Extensions/PaymentEndpoints.cs) and come back to the
    // charge on the student's page; removing a payment is a form of the page. Yannis' fee is moved a day and back.
    [Fact]
    public async Task ChangingAndWaivingACharge_ComeBackToTheCharge_NeedTheToken_AndStayInTheOrganisation()
    {
        int athens = Athens, patras = Patras;
        string yannis = factory.Query(db => db.Users.Single(u => u.Email == "yannis@demo.secretariart.app").Id);
        string month = Today.FirstOfMonth().ToString("yyyy-MM");
        string page = $"/admin/{athens}/payments/students/{yannis}";
        HttpClient admin = await SignedInAsync(Eleni);
        await admin.GetStringAsync(page); // opening the page makes this month's fee, if no test has yet
        Charge fee = factory.Query(db => db.Charges.Single(c => c.StudentId == yannis && c.Key!.EndsWith(month)));
        string change = $"/admin/{athens}/payments/charges/{fee.Id}";
        string amount = fee.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        HttpResponseMessage unreadable = await admin.SubmitFormAsync(page, change, new() { ["Amount"] = "12,50,0", ["DueOn"] = fee.DueOn.ToString("yyyy-MM-dd") });
        Assert.Contains("Enter the amount as a number, e.g. 12.50.", await PageAsync(unreadable));
        Assert.Equal(page, unreadable.RequestMessage!.RequestUri!.AbsolutePath);

        try
        {
            HttpResponseMessage moved = await admin.SubmitFormAsync(page, change, new() { ["Amount"] = amount, ["DueOn"] = fee.DueOn.AddDays(1).ToString("yyyy-MM-dd") });
            Assert.Contains($"due on {DisplayNames.LongDate(fee.DueOn.AddDays(1))}", await PageAsync(moved));
        }
        finally
        {
            await admin.SubmitFormAsync(page, change, new() { ["Amount"] = amount, ["DueOn"] = fee.DueOn.ToString("yyyy-MM-dd") });
        }
        Assert.Equal(fee.DueOn, factory.Query(db => db.Charges.Single(c => c.Id == fee.Id).DueOn));

        HttpResponseMessage noReason = await admin.SubmitFormAsync(page, $"{change}/waive", new() { ["Reason"] = "  " });
        Assert.Contains("Say why it's waived: the student sees it.", await PageAsync(noReason));

        HttpResponseMessage tokenless = await admin.PostAsync($"{change}/waive", new FormUrlEncodedContent(new Dictionary<string, string> { ["Reason"] = "Illness" }));
        Assert.Equal(HttpStatusCode.BadRequest, tokenless.StatusCode);

        HttpResponseMessage gone = await admin.SubmitFormAsync(page, page, new() { ["_handler"] = "delete-payment", ["DeletePaymentId"] = "999999" });
        Assert.Contains("That payment was already removed.", await PageAsync(gone));

        // Nikos, through his own school's address: no such charge there. Through Athens': access denied.
        HttpClient nikos = await SignedInAsync(Nikos);
        HttpResponseMessage own = await nikos.SubmitFormAsync($"/admin/{patras}/payments", $"/admin/{patras}/payments/charges/{fee.Id}/waive", new() { ["Reason"] = "Illness" });
        Assert.Contains("That charge doesn't exist any more.", await PageAsync(own));
        HttpResponseMessage theirs = await nikos.SubmitFormAsync($"/admin/{patras}/payments", $"{change}/waive", new() { ["Reason"] = "Illness" });
        Assert.Contains("/account/access-denied", theirs.RequestMessage!.RequestUri!.ToString());
        Assert.Null(factory.Query(db => db.Charges.Single(c => c.Id == fee.Id).CancelledAt));
    }

    [Fact]
    public async Task AStudentsPage_IsNotFound_ForSomeoneWhoIsntAStudentThere()
    {
        HttpClient admin = await SignedInAsync(Nikos);
        string giorgos = factory.Query(db => db.Users.Single(u => u.Email == "giorgos@demo.secretariart.app").Id);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/admin/{Patras}/payments/students/{giorgos}")).StatusCode);
    }

    // Step 21: the payment forms' toggles are WebAssembly islands (SecretariArt.Client/Payments). The server's first
    // paint must already be right (it's all a visitor without WebAssembly gets), a refused post must come back as typed,
    // and the islands' plain inputs must still post to the pages.
    [Fact]
    public async Task ThePriceTable_IsAnIsland_FirstPaintedByTheServer_AndARefusedPostKeepsEveryRowAsTyped()
    {
        int patras = Patras;
        string prices = $"/admin/{patras}/payments/prices";
        int ballet = factory.Query(db => db.Courses.Single(c => c.OrganizationId == patras && c.Name == "Ballet for beginners").Id);
        int contemporary = factory.Query(db => db.Courses.Single(c => c.OrganizationId == patras && c.Name == "Contemporary").Id);
        HttpClient admin = await SignedInAsync(Nikos);

        string page = await PageAsync(await admin.GetAsync(prices));
        Assert.Contains("\"type\":\"webassembly\"", page);
        Assert.Contains("CoursePrices", page);
        Assert.Contains("\"name\":\"Contemporary\"", IslandParameters(page));
        Assert.Matches(PriceBox("Contemporary", "15.00"), page);
        Assert.Contains("<option value=\"PerClass\" selected", page);
        Assert.Contains(">a class</span>", page);
        Assert.DoesNotMatch(@"<input(?=[^>]*aria-label=""Price of Contemporary"")(?=[^>]*\bdisabled\b)[^>]*>", page);

        // Ballet to "No price yet" (its box is off, so nothing is posted for it) and a price that isn't one.
        HttpResponseMessage refused = await admin.SubmitFormAsync(prices, prices, new()
        {
            ["Input.Courses[0].Id"] = ballet.ToString(), ["Input.Courses[0].Pricing"] = nameof(CoursePricing.NotSet),
            ["Input.Courses[1].Id"] = contemporary.ToString(), ["Input.Courses[1].Pricing"] = nameof(CoursePricing.Monthly), ["Input.Courses[1].Price"] = "abc",
        });
        string html = await PageAsync(refused);
        Assert.Contains("Contemporary: “abc” isn't an amount.", html);
        Assert.Matches(PriceBox("Contemporary", "abc"), html);
        Assert.Matches(@"<input(?=[^>]*aria-label=""Price of Ballet for beginners"")(?=[^>]*\bdisabled\b)[^>]*>", html);
        Assert.Matches(@"aria-label=""How Ballet for beginners is paid""[^>]*>\s*<option value=""NotSet"" selected", html);
        Assert.Matches(@"aria-label=""How Contemporary is paid""[^>]*>\s*<option value=""NotSet"">[^<]*</option>\s*<option value=""Monthly"" selected", html);
        Assert.Contains("\"pricing\":\"NotSet\"", IslandParameters(html));
        Assert.Equal((CoursePricing.Monthly, 60m), factory.Query(db => db.Courses.Where(c => c.Id == ballet).Select(c => ValueTuple.Create(c.Pricing, c.Price)).Single()));
        Assert.Equal((CoursePricing.PerClass, 15m), factory.Query(db => db.Courses.Where(c => c.Id == contemporary).Select(c => ValueTuple.Create(c.Pricing, c.Price)).Single()));
    }

    [Fact]
    public async Task TheNoShowFields_AreAnIsland_TheHoursHiddenUntilTicked_AndARefusedSaveKeepsWhatWasPosted()
    {
        int patras = Patras;
        string settings = $"/admin/{patras}/payments/settings";
        PaymentSettings current = factory.Query(db => db.PaymentSettings.Single(s => s.OrganizationId == patras));
        HttpClient admin = await SignedInAsync(Nikos);

        // Patras bills no-shows: ticked, the hours shown.
        string page = await PageAsync(await admin.GetAsync(settings));
        Assert.Contains("NoShowFields", page);
        Assert.Equal($"[true,\"{current.CancelHours}\",{{}}]", IslandParameters(page)); // BillNoShows, CancelHours (as text), Errors
        Assert.DoesNotMatch(@"<div class=""mb-3 cancel-hours""[^>]*\bhidden\b", page);

        // Unticked, with a day that isn't in every month: refused, still unticked, the hours hidden but there (posted).
        HttpResponseMessage unticked = await admin.SubmitFormAsync(settings, settings, new()
        {
            ["_handler"] = "settings", ["Input.DueDay"] = "31", ["Input.ReminderDays"] = "3", ["Input.CancelHours"] = "12",
        });
        string html = await PageAsync(unticked);
        Assert.Contains("Choose a day from 1 to 28, so it exists in every month.", html);
        Assert.DoesNotMatch(@"<input(?=[^>]*id=""bill-no-shows"")(?=[^>]*\bchecked\b)[^>]*>", html);
        Assert.Matches(@"<div class=""mb-3 cancel-hours""[^>]*\bhidden\b", html);
        Assert.Matches(@"<input(?=[^>]*name=""Input.CancelHours"")(?=[^>]*value=""12"")[^>]*>", html);

        // Ticked, with hours out of range: the message is under the hours, which are shown with what was typed.
        HttpResponseMessage hours = await admin.SubmitFormAsync(settings, settings, new()
        {
            ["_handler"] = "settings", ["Input.DueDay"] = "1", ["Input.ReminderDays"] = "3", ["Input.BillNoShows"] = "true", ["Input.CancelHours"] = "100",
        });
        html = await PageAsync(hours);
        Assert.Matches(@"<input(?=[^>]*id=""cancel-hours"")(?=[^>]*value=""100"")(?=[^>]*aria-invalid=""true"")(?=[^>]*aria-describedby=""cancel-hours-error cancel-help"")[^>]*>\s*<div id=""cancel-hours-error"" class=""invalid-feedback d-block"">Enter 0 to 72 hours.</div>", html);
        AssertErrorsLinked(html, "Enter 0 to 72 hours.");
        Assert.Matches(@"<input(?=[^>]*id=""bill-no-shows"")(?=[^>]*\bchecked\b)[^>]*>", html);
        Assert.DoesNotMatch(@"<div class=""mb-3 cancel-hours""[^>]*\bhidden\b", html);

        // Hours that aren't a whole number bind to nothing, but come back as typed, with a message (as InputNumber did).
        HttpResponseMessage fraction = await admin.SubmitFormAsync(settings, settings, new()
        {
            ["_handler"] = "settings", ["Input.DueDay"] = "1", ["Input.ReminderDays"] = "3", ["Input.BillNoShows"] = "true", ["Input.CancelHours"] = "1.5",
        });
        html = await PageAsync(fraction);
        Assert.Matches(@"<input(?=[^>]*id=""cancel-hours"")(?=[^>]*value=""1.5"")(?=[^>]*aria-invalid=""true"")[^>]*>\s*<div id=""cancel-hours-error"" class=""invalid-feedback d-block"">[^<]+</div>", html);
        Assert.Equal(current.CancelHours, factory.Query(db => db.PaymentSettings.Single(s => s.OrganizationId == patras).CancelHours));

        // Unticked with hours out of range: the hours are shown anyway, so the reason for refusing isn't hidden.
        HttpResponseMessage hidden = await admin.SubmitFormAsync(settings, settings, new()
        {
            ["_handler"] = "settings", ["Input.DueDay"] = "1", ["Input.ReminderDays"] = "3", ["Input.CancelHours"] = "100",
        });
        html = await PageAsync(hidden);
        Assert.Contains("Enter 0 to 72 hours.", html);
        Assert.DoesNotMatch(@"<div class=""mb-3 cancel-hours""[^>]*\bhidden\b", html);

        // The ticked box posts "true" (the island's value), and saves; the same values, so the demo data stays.
        HttpResponseMessage saved = await admin.SubmitFormAsync(settings, settings, new()
        {
            ["_handler"] = "settings", ["Input.DueDay"] = current.DueDay.ToString(), ["Input.ReminderDays"] = current.ReminderDays.ToString(),
            ["Input.BillNoShows"] = "true", ["Input.CancelHours"] = current.CancelHours.ToString(),
        });
        Assert.Contains("Payment settings saved.", await PageAsync(saved));
        Assert.True(factory.Query(db => db.PaymentSettings.Single(s => s.OrganizationId == patras).BillNoShows));
    }

    [Fact]
    public async Task TheDiscountFields_AreAnIsland_OneOffFieldsHiddenAtFirst_AndANamedDiscountStillSaves()
    {
        int athens = Athens;
        string stavros = factory.Query(db => db.Users.Single(u => u.Email == "stavros@demo.secretariart.app").Id);
        int siblings = factory.Query(db => db.Discounts.Single(d => d.OrganizationId == athens && d.Name == "Siblings").Id);
        string page = $"/admin/{athens}/payments/students/{stavros}";
        int before = factory.Query(db => db.StudentDiscounts.Count(d => d.StudentId == stavros));
        HttpClient admin = await SignedInAsync(Eleni);

        string html = await PageAsync(await admin.GetAsync(page));
        Assert.Contains("DiscountFields", html);
        Assert.Contains($"\"value\":\"{siblings}\"", IslandParameters(html));
        Assert.Matches(@"<div class=""col-4 custom-only""[^>]*\bhidden\b", html);
        Assert.Matches(@"<div class=""col-8 custom-only""[^>]*\bhidden\b", html);
        Assert.DoesNotMatch(@"<input(?=[^>]*id=""discount-percent"")(?=[^>]*\brequired\b)[^>]*>", html);
        Assert.Matches(@"<input(?=[^>]*id=""discount-reason"")(?=[^>]*maxlength=""\d+"")(?=[^>]*placeholder=""e.g. Teacher's child"")[^>]*>", html);
        Assert.Contains("<option value=\"all\" selected", html);
        Assert.DoesNotMatch(@"<select(?=[^>]*id=""discount-kind"")(?=[^>]*aria-invalid)[^>]*>", html);

        // Nothing chosen: the message under the choice, which is marked invalid for screen readers.
        HttpResponseMessage unchosen = await admin.SubmitFormAsync(page, page, new()
        {
            ["_handler"] = "discount", ["GiveDiscount.Kind"] = "", ["GiveDiscount.Scope"] = "all",
        });
        html = await PageAsync(unchosen);
        Assert.Contains("Choose a discount.", html);
        Assert.Matches(@"<select(?=[^>]*id=""discount-kind"")(?=[^>]*aria-invalid=""true"")[^>]*>", html);
        AssertErrorsLinked(html, "Choose a discount.");

        HttpResponseMessage given = await admin.SubmitFormAsync(page, page, new()
        {
            ["_handler"] = "discount", ["GiveDiscount.Kind"] = siblings.ToString(), ["GiveDiscount.Scope"] = "all",
        });
        Assert.Contains("Discount Siblings (25%) given", await PageAsync(given));
        int discount = factory.Query(db => db.StudentDiscounts.Single(d => d.StudentId == stavros && d.DiscountId == siblings).Id);

        // Put the demo data back.
        HttpResponseMessage removed = await admin.SubmitFormAsync(page, page, new()
        {
            ["_handler"] = "remove-discount", ["RemoveDiscountId"] = discount.ToString(),
        });
        Assert.Matches("Discount Siblings[^<]* removed.", await PageAsync(removed));
        Assert.Equal(before, factory.Query(db => db.StudentDiscounts.Count(d => d.StudentId == stavros)));
    }

    // A price box with what it holds (attributes in any order).
    private static string PriceBox(string course, string value) =>
        $@"<input(?=[^>]*aria-label=""Price of {course}"")(?=[^>]*value=""{Regex.Escape(value)}"")[^>]*>";

    // The page's WebAssembly islands' parameters: JSON, base64-encoded in each component marker (step 20).
    private static string IslandParameters(string html) =>
        string.Join(" ", Regex.Matches(html, "\"parameterValues\":\"([^\"]+)\"")
            .Select(m => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value))));
}
