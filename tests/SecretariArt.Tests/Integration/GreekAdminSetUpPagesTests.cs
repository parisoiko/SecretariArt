using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Models;

namespace SecretariArt.Tests.Integration;

// Greek step 4: the school's set-up as an admin sees it in Greek (Eleni at Athens Drama School, as seeded): Members
// with its remove, make-admin and reject pages, Rules, Classrooms, Courses, Groups, Bundles, Enrolments and Settings,
// read as they open and as they answer a refused save. Nothing is saved: every post here is refused, so the demo stays
// as seeded for the other tests of this class.
// "No English left" (GreekAccountPagesTests' check, whole words) allows what the schools and people typed, read from
// the database, and text marked lang="en": the bell's notices from before step 6. The confirm dialogs' words
// (data-confirm) are read too.
public class GreekAdminSetUpPagesTests(GreekStudentTeacherPagesTests.App factory) : IClassFixture<GreekStudentTeacherPagesTests.App>
{
    private const string Eleni = "eleni@demo.secretariart.app";       // admin, Athens (the only one)
    private const string Petros = "petros@demo.secretariart.app";     // teacher, Athens
    private const string Giorgos = "giorgos@demo.secretariart.app";   // student, Athens
    private const string Katerina = "katerina@demo.secretariart.app"; // waiting to join Athens

    private async Task<HttpClient> GreekAsync(string email)
    {
        HttpClient browser = factory.CreateBrowser();
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd("el-GR");
        await browser.SignInReadingAsync(email, Languages.Greek);
        return browser;
    }

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);

    private string UserId(string email) => factory.Query(db => db.Users.Single(u => u.Email == email).Id);

    // What the schools and people typed, shown as typed in every language. People by their whole name, and the school's
    // own people (members in any state: waiting, turned down, removed) by their first name and initials too; never a
    // last name alone, nor anyone else's: "Platform Admin" or a "Tester" must not open the words "Admin" and "Tester".
    private string[] Typed() => factory.Query(db =>
    {
        int athens = db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id;
        var members = db.Users.Where(u => db.Memberships.Any(m => m.UserId == u.Id && m.OrganizationId == athens)).AsEnumerable().ToList();
        IEnumerable<string?> words =
        [
            .. db.Organizations.Select(o => o.Name), .. db.Organizations.Select(o => o.City), .. db.Courses.Select(c => c.Name),
            .. db.Courses.Select(c => c.Description), .. db.Bundles.Select(b => b.Name), .. db.Bundles.Select(b => b.Description),
            .. db.CourseGroups.Select(g => g.Name), .. db.Classrooms.Select(c => c.Name), .. db.Classrooms.Select(c => c.Notes),
            .. db.Memberships.Select(m => m.RejectionReason), .. db.MembershipEvents.Select(e => e.Reason),
            .. members.SelectMany(u => new[] { u.FirstName, u.FullName, u.Initials }),
        ];
        return words.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w!).Distinct().ToArray();
    });

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    // A field's own message, as the page shows it under the field (FieldMessage or an island's FieldError).
    private static string MessageOf(string html, string id) =>
        Text(Regex.Match(html, $@"id=""{Regex.Escape(id)}""[^>]*>([^<]*)<").Groups[1].Value).Trim();

    [Fact]
    public async Task SetUpPages_InGreek_HaveNoEnglishLeft_EvenWhenRefusing()
    {
        int athens = Athens;
        string root = $"/admin/{athens}";
        (int room, int course, int group, int bundle, int katerina) = factory.Query(db => (
            db.Classrooms.First(c => c.OrganizationId == athens && c.Name == "Main stage").Id,
            db.Courses.First(c => c.OrganizationId == athens && c.Name == "Acting I").Id,
            db.CourseGroups.First(g => g.OrganizationId == athens && g.Course!.Name == "Acting I" && g.Name == "A").Id,
            db.Bundles.First(b => b.OrganizationId == athens).Id,
            db.Memberships.Single(m => m.OrganizationId == athens && m.User!.Email == Katerina && m.Status == MembershipStatus.Pending).Id));
        string petros = UserId(Petros), giorgos = UserId(Giorgos), eleni = UserId(Eleni);

        HttpClient browser = await GreekAsync(Eleni);
        var pages = new List<(string What, string Html)>();
        async Task<string> Get(string what, string url)
        {
            HttpResponseMessage response = await browser.GetAsync(url);
            Assert.True(response.IsSuccessStatusCode, $"{what}: {response.StatusCode}");
            string html = await response.Content.ReadAsStringAsync();
            pages.Add((what, html));
            return html;
        }
        async Task<string> Post(string what, string page, Dictionary<string, string> fields, string? action = null) =>
            await PostPairs(what, page, fields.ToList(), action);
        async Task<string> PostPairs(string what, string page, List<KeyValuePair<string, string>> fields, string? action = null)
        {
            HttpResponseMessage response = await browser.SubmitFormPairsAsync(page, action ?? page, fields);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{what}: {response.StatusCode}");
            string html = await response.Content.ReadAsStringAsync();
            pages.Add((what, html));
            return html;
        }

        // ---- Members, and the pages it opens ----
        string members = Text(await Get("Members", $"{root}/members"));
        Assert.Contains("data-confirm=\"Να δημιουργηθεί νέος κωδικός; Ο τωρινός κωδικός και ο σύνδεσμος θα πάψουν να ισχύουν.\"", members);
        Assert.Contains("Σε αναμονή έγκρισης", members);
        Assert.Contains("<span class=\"role-badge role-admin\">Διαχειριστής</span>", members);
        await Get("Remove a teacher", $"{root}/members/{petros}/remove");
        await Get("Remove a student", $"{root}/members/{giorgos}/remove");
        string self = Text(await Get("Remove yourself, the only admin", $"{root}/members/{eleni}/remove"));
        Assert.Contains("Κανένα άλλο μέλος δεν έχει δικαιώματα διαχείρισης εδώ", self);
        await Get("Make admin", $"{root}/members/{petros}/make-admin");
        await Get("Reject", $"{root}/members/{katerina}/reject");

        string removeNothing = Text(await Post("Remove: nothing ticked", $"{root}/members/{petros}/remove", new() { ["_handler"] = "remove-member" }));
        Assert.Equal("Επιλέξτε τους ρόλους προς αφαίρεση.", MessageOf(removeNothing, "roles-error"));
        string rejectEmpty = Text(await Post("Reject: no reason", $"{root}/members/{katerina}/reject", new() { ["Input.Reason"] = "" }));
        Assert.Equal("Γράψτε μια αιτιολογία, για να ξέρει το άτομο τον λόγο.", MessageOf(rejectEmpty, "reason-error"));

        // ---- Rules (with the island's first paint) ----
        string rules = Text(await Get("Rules", $"{root}/rules"));
        Assert.Contains("Με λίγα λόγια", rules);
        // Each field's own check first; the checks between fields once those pass (as DataAnnotations runs them).
        string rulesRefused = Text(await PostPairs("Rules: refused fields", $"{root}/rules",
        [
            new("_handler", "rules"), new("Input.DayStarts", "10:00"), new("Input.DayEnds", "22:00"), new("Input.SlotMinutes", "15"),
            new("Input.MinSessionMinutes", "45"), new("Input.MaxSessionMinutes", "90"), new("Input.MinSessionsPerWeek", "1"),
            new("Input.MaxSessionsPerWeek", "3"), new("Input.BreakBetweenSessionsMinutes", "500"),
        ]));
        Assert.Equal("Επιλέξτε τουλάχιστον μία ημέρα διδασκαλίας.", MessageOf(rulesRefused, "days-error"));
        Assert.Equal("Γράψτε από 0 έως 120 λεπτά.", MessageOf(rulesRefused, "break-error"));
        string rulesCompared = Text(await PostPairs("Rules: refused comparisons", $"{root}/rules",
        [
            new("_handler", "rules"), new("Input.Days", "Monday"), new("Input.DayStarts", "18:00"), new("Input.DayEnds", "10:00"),
            new("Input.SlotMinutes", "15"), new("Input.MinSessionMinutes", "45"), new("Input.MaxSessionMinutes", "90"),
            new("Input.MinSessionsPerWeek", "1"), new("Input.MaxSessionsPerWeek", "3"), new("Input.BreakBetweenSessionsMinutes", "10"),
            new("Input.TermStarts", "2026-09-14"),
        ]));
        Assert.Equal("Η ημέρα πρέπει να τελειώνει μετά την έναρξή της.", MessageOf(rulesCompared, "day-ends-error"));
        Assert.Equal("Συμπληρώστε και τις δύο ημερομηνίες της περιόδου ή καμία.", MessageOf(rulesCompared, "term-ends-error"));
        // The summary beside the form is worded in Greek too, from what was typed.
        Assert.Contains("Ώρες μαθημάτων Δευ, 18:00 έως 10:00", Regex.Replace(rulesCompared, "<[^>]+>", ""));

        // ---- Classrooms ----
        string classrooms = Text(await Get("Classrooms", $"{root}/classrooms"));
        Assert.Contains("data-confirm=\"Να διαγραφεί η αίθουσα Main stage;\"", classrooms);
        await Get("Classroom: new", $"{root}/classrooms/new");
        await Get("Classroom: edit", $"{root}/classrooms/{room}/edit");
        string roomEmpty = Text(await Post("Classroom: empty", $"{root}/classrooms/new", new() { ["Input.Name"] = "", ["Input.Capacity"] = "" }));
        Assert.Equal("Δώστε ένα όνομα στην αίθουσα.", MessageOf(roomEmpty, "name-error"));
        Assert.Equal("Γράψτε πόσα άτομα χωράει.", MessageOf(roomEmpty, "capacity-error"));
        string roomTaken = Text(await Post("Classroom: name taken", $"{root}/classrooms/new",
            new() { ["Input.Name"] = "main stage", ["Input.Capacity"] = "10", ["Input.Floor"] = nameof(FloorType.Standard) }));
        Assert.Equal("Υπάρχει ήδη αίθουσα με το όνομα Main stage.", MessageOf(roomTaken, "name-error"));

        // ---- Courses and groups ----
        await Get("Courses", $"{root}/courses");
        await Get("Course: new", $"{root}/courses/new");
        await Get("Course: edit", $"{root}/courses/{course}/edit");
        string details = Text(await Get("Course", $"{root}/courses/{course}"));
        Assert.Contains("data-confirm=\"Να διαγραφεί το μάθημα Acting I, μαζί με", details);
        Assert.Contains("Η διαγραφή δεν αναιρείται.", details);
        Assert.Contains("data-confirm=\"Να διαγραφεί το τμήμα A του μαθήματος Acting I;", details);
        await Get("Group: new", $"{root}/courses/{course}/groups/new");
        await Get("Group: edit", $"{root}/courses/groups/{group}/edit");
        string courseTaken = Text(await Post("Course: name taken", $"{root}/courses/new",
            new() { ["Input.Name"] = "acting i", ["Input.SessionMinutes"] = "120", ["Input.SessionsPerWeek"] = "1" }));
        Assert.Equal("Υπάρχει ήδη μάθημα με το όνομα Acting I.", MessageOf(courseTaken, "name-error"));
        string courseLength = Text(await Post("Course: length outside the rules", $"{root}/courses/new",
            new() { ["Input.Name"] = "Μάσκα", ["Input.SessionMinutes"] = "10", ["Input.SessionsPerWeek"] = "1" }));
        Assert.Matches(@"^Οι ώρες μαθήματος πρέπει να διαρκούν από \d.* έως \d.* \(δείτε τους κανόνες\)\.$", MessageOf(courseLength, "minutes-error"));
        string courseEmpty = Text(await Post("Course: empty", $"{root}/courses/new", new() { ["Input.Name"] = "" }));
        Assert.Equal("Δώστε ένα όνομα στο μάθημα.", MessageOf(courseEmpty, "name-error"));
        string tooFew = Text(await Post("Group: fewer places than students", $"{root}/courses/groups/{group}/edit",
            new() { ["Input.Name"] = "A", ["Input.Capacity"] = "1", ["Input.TeacherId"] = UserId("dimitra@demo.secretariart.app") }));
        Assert.Matches(@"^Το τμήμα A έχει ήδη \d+ εγγραφ(ή|ές)· οι θέσεις του δεν μπορούν να είναι λιγότερες\.$", MessageOf(tooFew, "capacity-error"));

        // ---- Bundles ----
        string bundles = Text(await Get("Bundles", $"{root}/bundles"));
        Assert.Contains("data-confirm=\"Να διαγραφεί το πακέτο μαθημάτων Year 1 – Acting;", bundles);
        await Get("Bundle: new", $"{root}/bundles/new");
        await Get("Bundle: edit", $"{root}/bundles/{bundle}/edit");
        string bundleEmpty = Text(await Post("Bundle: empty", $"{root}/bundles/new", new() { ["Input.Name"] = "" }));
        Assert.Equal("Δώστε ένα όνομα στο πακέτο μαθημάτων, π.χ. Α΄ έτος.", MessageOf(bundleEmpty, "name-error"));
        Assert.Equal("Επιλέξτε τουλάχιστον ένα μάθημα.", MessageOf(bundleEmpty, "courses-error"));

        // ---- Enrolments ----
        await Get("Enrolments", $"{root}/enrolments");
        await Get("Enrolments: no match", $"{root}/enrolments?search=ζζζ");
        string student = Text(await Get("A student's enrolments", $"{root}/enrolments/students/{giorgos}"));
        Assert.Contains("data-confirm=\"Να αφαιρεθεί η εγγραφή (Giorgos", student);
        string noGroup = Text(await Post("Enrol: no group chosen", $"{root}/enrolments/students/{giorgos}", new() { ["_handler"] = "group" }));
        Assert.Contains("Επιλέξτε μάθημα και τμήμα.", noGroup);

        // ---- Settings ----
        // The sender in Greek, as a Greek reader's emails say it (Greek step 7); the school's name as typed.
        string settings = await Get("Settings", $"{root}/settings");
        Assert.Contains("<strong><span>Athens Drama School</span> μέσω SecretariArt</strong>", System.Net.WebUtility.HtmlDecode(settings));
        string notOne = Text(await Post("Settings: not one address", $"{root}/settings",
            new() { ["Input.OfficeEmail"] = "Office <office@athensdrama.test>" }));
        Assert.Equal("Γράψτε μία διεύθυνση email, π.χ. office@example.com.", MessageOf(notOne, "office-email-error"));
        Assert.Null(factory.Query(db => db.Organizations.Single(o => o.Id == athens).OfficeEmail));

        string[] typed = Typed();
        var problems = pages
            .Select(p => (p.What, Lang: Regex.Match(p.Html, "<html lang=\"([^\"]*)\"").Groups[1].Value,
                Words: GreekAccountPagesTests.EnglishWords(p.Html, typed)))
            .Where(p => p.Lang != "el-GR" || p.Words.Count > 0)
            .Select(p => $"{p.What} ({p.Lang}): {string.Join(", ", p.Words)}")
            .ToList();
        Assert.True(problems.Count == 0, "English left on Greek pages:\n" + string.Join("\n", problems));
        Assert.True(pages.Count >= 35, $"Only {pages.Count} pages read.");
    }

    // Membership history, steps 4 and 5: a person's history and the school's Member changes in Greek, filled in from the demo's rows (the note that earlier
    // changes weren't recorded one by one, the school's first admin) and recorded as it happens (a turn-down with its
    // reason, asking again, a removal, "by you", another admin by name, removing themselves). The recorded events are
    // added for the test and taken away after.
    [Fact]
    public async Task HistoryPages_InGreek_HaveNoEnglishLeft()
    {
        int athens = Athens;
        string root = $"/admin/{athens}/members";
        string eleni = UserId(Eleni), katerina = UserId(Katerina), petros = UserId(Petros);
        HttpClient browser = await GreekAsync(Eleni);
        var pages = new List<(string What, string Html)>();
        async Task<string> Get(string what, string url)
        {
            HttpResponseMessage response = await browser.GetAsync(url);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{what}: {response.StatusCode}");
            string html = await response.Content.ReadAsStringAsync();
            pages.Add((what, html));
            return Text(html);
        }

        string own = await Get("History: the first admin", $"{root}/{eleni}/history");
        Assert.Contains("Ιστορικό: Eleni Papadopoulou", own);
        Assert.Contains("Ορίστηκε πρώτος διαχειριστής της σχολής", own);
        Assert.Contains("όταν το SecretariArt ενέκρινε τη σχολή", own);
        Assert.Contains("Οι παλαιότερες αλλαγές δεν καταγράφονταν μία μία", own);
        await Get("History: a teacher", $"{root}/{UserId(Petros)}/history");
        string giorgos = await Get("History: a student", $"{root}/{UserId(Giorgos)}/history");
        Assert.Contains("Εγκρίθηκε ως «Σπουδαστής»", giorgos);

        int membership = factory.Query(db => db.Memberships.Single(m => m.OrganizationId == athens && m.UserId == katerina).Id);
        DateTime now = factory.UtcNow;
        List<int> added = factory.Query(db =>
        {
            var events = new List<MembershipEvent>
            {
                new() { Kind = MembershipEventKind.TurnedDown, At = now.AddMinutes(1), ById = eleni, Reason = "No places this term" },
                new() { Kind = MembershipEventKind.AskedAgainAfterTurnDown, At = now.AddMinutes(2), ById = katerina },
                new() { Kind = MembershipEventKind.Approved, At = now.AddMinutes(3), ById = eleni },
                new() { Kind = MembershipEventKind.Removed, At = now.AddMinutes(4), ById = eleni },
                new() { Kind = MembershipEventKind.AskedAgainAfterRemoval, At = now.AddMinutes(5), ById = katerina },
                // Decided by someone else (named), and a removal of their own doing.
                new() { Kind = MembershipEventKind.Approved, At = now.AddMinutes(6), ById = petros },
                new() { Kind = MembershipEventKind.Removed, At = now.AddMinutes(7), ById = katerina },
            };
            foreach (MembershipEvent e in events)
            {
                (e.OrganizationId, e.MembershipId, e.UserId, e.Role) = (athens, membership, katerina, MembershipRole.Student);
            }
            db.MembershipEvents.AddRange(events);
            db.SaveChanges();
            return events.Select(e => e.Id).ToList();
        });
        string[] typed;
        try
        {
            string recorded = await Get("History: recorded changes", $"{root}/{katerina}/history");
            Assert.Contains("Απορρίφθηκε το αίτημα εγγραφής ως «Σπουδαστής»", recorded);
            Assert.Contains("Αιτιολογία: «No places this term»", recorded);
            Assert.Contains("από εσάς", recorded);
            Assert.Contains("από τη διαχείριση (Petros Antoniou)", Regex.Replace(recorded, "<[^>]+>", ""));
            Assert.Contains("Αποχώρησε ως «Σπουδαστής»", recorded);
            Assert.Contains("σε αναμονή έγκρισης", recorded);

            // Step 5: the school's Member changes, whole and searched (the recorded events above at its top).
            string changes = await Get("Member changes", $"{root}/changes");
            Assert.Contains("Αλλαγές μελών", changes);
            Assert.Contains("Απορρίφθηκε το αίτημα εγγραφής ως «Σπουδαστής»", changes);
            string searched = await Get("Member changes: a search", $"{root}/changes?q=Katerina");
            Assert.Contains("Αποχώρησε ως «Σπουδαστής»", searched);
            string none = await Get("Member changes: nothing found", $"{root}/changes?q={Uri.EscapeDataString("Κανένας")}");
            Assert.Contains("Δεν βρέθηκαν αλλαγές για κανένα μέλος που να ταιριάζει με «Κανένας».", Regex.Replace(none, "<[^>]+>", ""));
        }
        finally
        {
            // What was typed, the added reason with it, before it goes.
            typed = Typed();
            factory.Query(db => db.MembershipEvents.Where(e => added.Contains(e.Id)).ExecuteDelete());
        }

        var problems = pages
            .Select(p => (p.What, Lang: Regex.Match(p.Html, "<html lang=\"([^\"]*)\"").Groups[1].Value,
                Words: GreekAccountPagesTests.EnglishWords(p.Html, typed)))
            .Where(p => p.Lang != "el-GR" || p.Words.Count > 0)
            .Select(p => $"{p.What} ({p.Lang}): {string.Join(", ", p.Words)}")
            .ToList();
        Assert.True(problems.Count == 0, "English left on Greek pages:\n" + string.Join("\n", problems));
    }

    // The answers to the admin who pressed are theirs: a refusal that changes nothing, said in Greek at the top of the
    // page it comes back to (a flash, not a field).
    [Fact]
    public async Task AnAnswerAfterARedirect_IsInTheAdminsLanguage()
    {
        int athens = Athens;
        HttpClient browser = await GreekAsync(Eleni);

        HttpResponseMessage response = await browser.SubmitFormAsync($"/admin/{athens}/classrooms", $"/admin/{athens}/classrooms",
            new() { ["_handler"] = "delete", ["DeleteId"] = "999999" });

        Assert.Contains("Δεν βρήκαμε αυτή την αίθουσα.", Text(await response.Content.ReadAsStringAsync()));
    }

    // The check reads the confirm dialogs' words: one left in English is found among the typed names.
    [Fact]
    public void TheCheck_ReadsTheConfirmDialogs()
    {
        string[] typed = Typed();
        // A name that isn't the school's own (the platform admin is "Platform Admin") opens no word of ours.
        Assert.Equal(["Admin"], GreekAccountPagesTests.EnglishWords("<label>Admin</label>", typed));
        Assert.Equal(["Tester"], GreekAccountPagesTests.EnglishWords("<label>Tester</label>", typed));
        Assert.Equal(["Delete"], GreekAccountPagesTests.EnglishWords("<button data-confirm=\"Delete Main stage?\">Διαγραφή</button>", typed));
        Assert.Empty(GreekAccountPagesTests.EnglishWords("<button data-confirm=\"Να διαγραφεί η αίθουσα Main stage;\">Διαγραφή</button>", typed));
    }
}
