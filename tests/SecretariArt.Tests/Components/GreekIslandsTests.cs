using SecretariArt.Client.Payments;
using Bunit;
using SecretariArt.Client.Courses;
using SecretariArt.Client.Members;
using SecretariArt.Client.Rules;
using SecretariArt.Tests.Integration;

namespace SecretariArt.Tests.Components;

// Greek step 4: the set-up pages' WebAssembly islands on a Greek page. In the browser .NET starts in the page's
// culture (site.js passes <html lang>), so each island reads its words in Greek; here the thread's culture stands in for
// it, for the first render and for everything typed or pressed after. Typed names stay as typed.
public class GreekIslandsTests : WebAssemblyIslandTest
{
    private static string Spaced(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void TheRulesFields_SpeakGreek_AndTheirSummaryFollowsTheForm()
    {
        TestCulture.In(TestCulture.Greek, () =>
        {
            IRenderedComponent<RulesFields> cut = Render<RulesFields>(p => p
                .Add(c => c.State, new RulesState
                {
                    Days = ["Monday", "Tuesday", "Wednesday"], DayStarts = "10:00", DayEnds = "22:00", SlotMinutes = 15,
                    MinSessionMinutes = 45, MaxSessionMinutes = 90, MinSessionsPerWeek = 1, MaxSessionsPerWeek = 3, BreakBetweenSessionsMinutes = 10,
                })
                .Add(c => c.SlotChoices, [5, 10, 15, 30, 60])
                .Add(c => c.Errors, new Dictionary<string, string> { ["DayEnds"] = "Η ημέρα πρέπει να τελειώνει μετά την έναρξή της." })
                .Add(c => c.Saved, false)
                .Add(c => c.SavedText, "Δεν έχει αποθηκευτεί ακόμη"));

            Assert.Contains("Ώρες μαθήματος Δευ–Τετ, 10:00 έως 22:00", Spaced(cut.Find(".summary-list").TextContent));
            Assert.Equal("Με λίγα λόγια", cut.Find("#summary").TextContent);
            Assert.Equal("Αποθήκευση κανόνων", cut.Find("button[type=submit]").TextContent);
            Assert.Equal(["Δευ", "Τρί", "Τετ", "Πέμ", "Παρ", "Σάβ", "Κυρ"], cut.FindAll(".day-toggle span").Select(s => s.TextContent));
            Assert.Equal("στο τέταρτο της ώρας", cut.Find("#slot option[value='15']").TextContent);
            Assert.Equal("Μικρότερη διάρκεια, σε λεπτά", cut.Find("#min-session").GetAttribute("aria-label"));
            // A message handed in from the server stays under its field, linked to it.
            Assert.Equal("Η ημέρα πρέπει να τελειώνει μετά την έναρξή της.", cut.Find("#day-ends-error").TextContent);
            Assert.Equal("true", cut.Find("#day-ends").GetAttribute("aria-invalid"));

            cut.Find("input[value=Friday]").Change(true);
            cut.Find("#hours").Input("4");

            string summary = Spaced(cut.Find(".summary-list").TextContent);
            Assert.Contains("Ώρες μαθήματος Δευ, Τρί, Τετ, Παρ, 10:00 έως 22:00", summary);
            Assert.Contains("Κανείς δεν διδάσκει πάνω από 4 ώ. την ημέρα", summary);
            Assert.Empty(GreekAccountPagesTests.EnglishWords(cut.Markup));
            return cut;
        });
    }

    [Fact]
    public void ThePeopleTable_SpeaksGreek_AndItsFiltersStillWork()
    {
        List<PersonRow> people =
        [
            new("Eleni Papadopoulou", null, "EP", "eleni@demo.example", "6900000001", ["Admin"], IsMe: true),
            new("Petros Kostas", null, "PK", "petros@demo.example", null, ["Admin", "Teacher"], IsMe: false, RemoveUrl: "admin/1/members/p1/remove",
                MadeAdmin: new MadeAdminNote("Eleni Papadopoulou", null, "7 Δεκ 2026")),
            new("Γιάννης Νικολάου", "el", "ΓΝ", "yannis@demo.example", null, ["Student"], IsMe: false, MakeAdminUrl: "admin/1/members/y1/make-admin"),
        ];
        TestCulture.In(TestCulture.Greek, () =>
        {
            IRenderedComponent<PeopleTable> cut = Render<PeopleTable>(p => p.Add(c => c.People, people));

            Assert.Equal(["Όλοι 3", "Διαχειριστές 2", "Εκπαιδευτικοί 1", "Σπουδαστές 1"], cut.FindAll(".segmented button").Select(b => Spaced(b.TextContent)));
            Assert.Equal("Eleni Papadopoulou (εσείς)", cut.FindAll("tbody .fw-medium")[0].TextContent);
            Assert.Equal(["Διαχειριστής", "Διαχειριστής", "Εκπαιδευτικός", "Σπουδαστής"], cut.FindAll(".role-badge").Select(b => b.TextContent));
            Assert.Contains("Ορίστηκε «Διαχειριστής» στις 7 Δεκ 2026 από τη διαχείριση (Eleni Papadopoulou)", cut.FindAll("td .text-muted.small").Select(e => Spaced(e.TextContent)));
            Assert.Equal("Αφαίρεση Petros Kostas…", cut.Find("a.btn-outline-danger").TextContent);
            Assert.Equal("Ανάθεση δικαιωμάτων διαχείρισης Γιάννης Νικολάου…", cut.Find("a.btn-outline-secondary").TextContent);
            Assert.Equal("Αναζήτηση με όνομα, email ή τηλέφωνο", cut.Find("input[type=search]").GetAttribute("placeholder"));
            Assert.Empty(GreekAccountPagesTests.EnglishWords(cut.Markup, ["Eleni Papadopoulou", "Petros Kostas", "EP", "PK"]));

            cut.FindAll(".segmented button").Single(b => b.TextContent.Contains("Εκπαιδευτικοί")).Click();
            Assert.Equal(["Petros Kostas"], cut.FindAll("tbody .fw-medium").Select(n => n.TextContent));
            cut.Find("input[type=search]").Input("zzz");
            Assert.Equal("Κανένα αποτέλεσμα.", cut.Find("[role=status]").TextContent);
            return cut;
        });
    }

    [Fact]
    public void TheStudentPicker_SpeaksGreek()
    {
        TestCulture.In(TestCulture.Greek, () =>
        {
            IRenderedComponent<StudentPicker> cut = Render<StudentPicker>(p => p.Add(c => c.Students,
                [new StudentChoice("u-maria", "Maria Georgiou", null), new StudentChoice("u-yannis", "Γιάννης Νικολάου", "el")]));

            var filter = cut.Find("input[type=search]");
            Assert.Equal("Φιλτράρισμα με όνομα", filter.GetAttribute("placeholder"));
            Assert.Equal("Φιλτράρισμα σπουδαστών με όνομα", filter.GetAttribute("aria-label"));
            filter.Input("γιαννης");
            Assert.True(cut.Find("input[value='u-maria']").ParentElement!.HasAttribute("hidden"));
            return cut;
        });
    }

    // Greek step 5: the Courses table on Prices. The ways to pay come worded from the server (Choice labels); the
    // island's own words, the unit after the amount and a problem under its box are Greek.
    [Fact]
    public void ThePrices_SpeakGreek_AndTheUnitFollowsTheChoice()
    {
        TestCulture.In(TestCulture.Greek, () =>
        {
            List<Choice> ways = [new("NotSet", "Χωρίς τιμή ακόμη"), new("Monthly", "Μηνιαία δίδακτρα"), new("PerClass", "Ανά ώρα μαθήματος που παρακολουθείται")];
            IRenderedComponent<CoursePrices> cut = Render<CoursePrices>(p => p
                .Add(c => c.Rows, [new CoursePriceField { Id = 1, Name = "Acting", Pricing = "Monthly", Price = "-5", Error = "Η τιμή δεν μπορεί να είναι αρνητική." }])
                .Add(c => c.Options, ways));

            Assert.Equal(["Μάθημα", "Πληρωμή", "Τιμή (€)"], cut.FindAll("th").Select(t => t.TextContent));
            Assert.Equal("ανά μήνα", cut.Find("#unit-0").TextContent);
            Assert.Equal("Τιμή: Acting", cut.Find("#price-0").GetAttribute("aria-label"));
            Assert.Equal("Τρόπος πληρωμής: Acting", cut.Find("#pricing-0").GetAttribute("aria-label"));
            Assert.Equal("Η τιμή δεν μπορεί να είναι αρνητική.", cut.Find("#price-0-error").TextContent);
            Assert.Equal("true", cut.Find("#price-0").GetAttribute("aria-invalid"));

            cut.Find("#pricing-0").Change("PerClass");

            Assert.Equal("ανά ώρα μαθήματος", cut.Find("#unit-0").TextContent);
            Assert.Empty(GreekAccountPagesTests.EnglishWords(cut.Markup, ["Acting"]));
            return cut;
        });
    }

    // The discount fields and the no-show fields on the payment pages, in Greek.
    [Fact]
    public void TheDiscountAndNoShowFields_SpeakGreek()
    {
        TestCulture.In(TestCulture.Greek, () =>
        {
            IRenderedComponent<DiscountFields> discount = Render<DiscountFields>(p => p
                .Add(c => c.Named, [new Choice("3", "Siblings (25%)")])
                .Add(c => c.Scopes, [new Choice("all", "Όλα")])
                .Add(c => c.Kind, DiscountFields.CustomKind)
                .Add(c => c.ReasonMaxLength, 200));
            Assert.Equal(["Επιλέξτε…", "Siblings (25%)", "Έκτακτη…"], discount.FindAll("#discount-kind option").Select(o => o.TextContent));
            Assert.Equal("π.χ. Παιδί εκπαιδευτικού", discount.Find("#discount-reason").GetAttribute("placeholder"));
            Assert.Empty(GreekAccountPagesTests.EnglishWords(discount.Markup, ["Siblings"]));

            IRenderedComponent<NoShowFields> noShows = Render<NoShowFields>(p => p.Add(c => c.BillNoShows, true).Add(c => c.CancelHours, "4"));
            Assert.Equal("Χρέωση όσων δηλώνουν παρουσία αλλά δεν έρχονται", noShows.Find("label[for=bill-no-shows]").TextContent);
            Assert.Empty(GreekAccountPagesTests.EnglishWords(noShows.Markup));
            return noShows;
        });
    }
}
