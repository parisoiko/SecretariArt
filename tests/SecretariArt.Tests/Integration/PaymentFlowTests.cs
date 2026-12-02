using System.Net;
using SecretariArt.Models;
using SecretariArt.Services;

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
        Assert.False(factory.Query(db => db.Charges.Any(c => c.StudentId == stavros && c.Kind == ChargeKind.Other)));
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
        Assert.Contains("Choose a day from 1 to 28, so it exists in every month.", await PageAsync(day));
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
}
