using SecretariArt.Client.Rules;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Services;
using SecretariArt.ViewModels;
using ClientMembers = SecretariArt.Client.Resources.MembersText;
using ClientRules = SecretariArt.Client.Resources.RulesText;
using ClientWords = SecretariArt.Client.Text.Words;

namespace SecretariArt.Tests.Services;

// Greek step 4: the words the set-up pages look up by a key made at run time (a role, a step of the checklist, a
// slot), which the scan of literal keys can't see, are there in both languages; validation messages named by the
// admin forms exist; and the words built from parts (roles in a sentence, durations, the rules' summary) read right.
public partial class GreekResourcesTests
{
    // Words found under their key in both languages: English (not the key itself) and Greek, and not the same.
    private static void AssertSentence(string english, string greek, string key)
    {
        Assert.False(string.IsNullOrWhiteSpace(english) || english == key, $"{key}: no English");
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(greek, @"\p{IsGreek}"), $"{key}: no Greek ({greek})");
        Assert.NotEqual(english, greek);
    }

    [Fact]
    public void EveryRoleKey_OfTheSetUpPages_IsInBothLanguages()
    {
        foreach (MembershipRole role in Enum.GetValues<MembershipRole>())
        {
            foreach (string key in new[] { $"Approve.Done.{role}", $"Reject.Done.{role}", $"Reject.Details.{role}", $"Role.InSentence.{role}" })
            {
                AssertSentence(ResourceText.Get<AdminText>(key, TestCulture.English), ResourceText.Get<AdminText>(key, TestCulture.Greek), key);
            }
            foreach (string key in new[] { $"Role.{role}", $"People.Filter.{role}" })
            {
                string english = ClientWords.Get<ClientMembers>(key, TestCulture.English), greek = ClientWords.Get<ClientMembers>(key, TestCulture.Greek);
                Assert.NotEqual(key, english);
                Assert.Matches(@"\p{IsGreek}", greek);
            }
        }
    }

    [Fact]
    public void EveryStepOfTheChecklist_IsInBothLanguages()
    {
        var steps = new SetupProgress(false, false, false, false, false).Steps;
        Assert.Equal(5, steps.Count);
        foreach (SetupStep step in steps)
        {
            AssertSentence(ResourceText.Get<AdminText>(step.Label, TestCulture.English), ResourceText.Get<AdminText>(step.Label, TestCulture.Greek), step.Label);
        }
        // The capped lists' words (Members' Counted) and the office email's refusal, a key the tests share.
        foreach (string key in new[] { "Members.TurnedDown.Latest", "Members.Removed.Latest", "Members.TurnedDown.Count.One", "Members.Removed.Count.Other",
                     OrganizationService.InvalidOfficeEmail, "Course.Problem.Length", "Course.Problem.Step", "Course.Problem.Frequency",
                     "Clash.Elsewhere" })
        {
            Assert.NotEqual(key, ResourceText.Get<AdminText>(key, TestCulture.English));
            Assert.Matches(@"\p{IsGreek}", ResourceText.Get<AdminText>(key, TestCulture.Greek));
        }
    }

    // Every message the set-up forms name (ErrorMessageResourceName) is a Messages property with words in both
    // languages: a misspelt name would throw only when the field is refused.
    [Fact]
    public void EveryValidationMessage_OfTheSetUpForms_IsInBothLanguages()
    {
        Type[] forms = [typeof(RulesViewModel), typeof(ClassroomViewModel), typeof(CourseViewModel), typeof(GroupViewModel), typeof(BundleViewModel),
            typeof(RejectViewModel), typeof(OrganizationSettingsViewModel)];
        var names = forms.SelectMany(f => f.GetProperties())
            .SelectMany(p => p.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.ValidationAttribute), true)
                .Cast<System.ComponentModel.DataAnnotations.ValidationAttribute>())
            .Select(a =>
            {
                Assert.True(a.ErrorMessageResourceType == typeof(Messages), $"{a.GetType().Name} has its own English message ({a.ErrorMessage}).");
                return a.ErrorMessageResourceName!;
            })
            .Distinct().ToList();
        Assert.Contains(nameof(Messages.MinutesBetween), names);
        foreach (string name in names)
        {
            AssertSentence(ResourceText.Get<ValidationText>(name, TestCulture.English), ResourceText.Get<ValidationText>(name, TestCulture.Greek), name);
        }
        Assert.Equal("Γράψτε από 5 έως 600 λεπτά.", TestCulture.In(TestCulture.Greek, () =>
            new System.ComponentModel.DataAnnotations.RangeAttribute(5, 600)
            {
                ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.MinutesBetween),
            }.FormatErrorMessage("x")));
    }

    // Roles in a sentence: English nouns with their article, Greek quoted labels with none (owner, Q6 A).
    [Fact]
    public void RolesInASentence_ReadEachLanguagesWay()
    {
        MembershipRole[] two = [MembershipRole.Student, MembershipRole.Teacher];
        Assert.Equal("a teacher and student", DisplayNames.RolesInSentence(two, article: true));
        Assert.Equal("an admin", DisplayNames.RolesInSentence([MembershipRole.Admin], article: true));
        Assert.Equal("«Εκπαιδευτικός» και «Σπουδαστής»", DisplayNames.RolesInSentence(two, article: true, TestCulture.Greek));
        Assert.Equal("1 h 30 min", DisplayNames.Minutes(90));
        Assert.Equal("1 ώ. 30 λεπ.", DisplayNames.Minutes(90, TestCulture.Greek));
        Assert.Equal("45 λεπ.", DisplayNames.Minutes(45, TestCulture.Greek));
    }

    // "In short" on the Rules page, worded by the same code on the server and in the browser.
    [Fact]
    public void TheRulesSummary_ReadsInGreek()
    {
        var rules = new RulesState
        {
            Days = ["Monday", "Tuesday", "Wednesday"], DayStarts = "10:00", DayEnds = "22:00", SlotMinutes = 15,
            MinSessionMinutes = 45, MaxSessionMinutes = 90, MinSessionsPerWeek = 1, MaxSessionsPerWeek = 3,
            BreakBetweenSessionsMinutes = 10, MaxTeachingHoursPerDay = 6, TermStarts = "2026-09-14", TermEnds = "2027-06-18",
        };
        string[] lines = RulesSummary.Lines(rules, TestCulture.Greek).Select(l => l.Before + l.Strong + l.After).ToArray();

        Assert.Equal("Ώρες μαθήματος Δευ–Τετ, 10:00 έως 22:00", lines[0]);
        Assert.Equal("Κάθε ώρα μαθήματος διαρκεί 45 λεπ. έως 1 ώ. 30 λεπ. και αρχίζει στο τέταρτο της ώρας", lines[1]);
        Assert.Equal("Κάθε μάθημα γίνεται 1 έως 3 φορές την εβδομάδα", lines[2]);
        Assert.Equal("10 λεπ. ελεύθερα σε μια αίθουσα ανάμεσα σε ώρες μαθήματος", lines[3]);
        Assert.Equal("Κανείς δεν διδάσκει πάνω από 6 ώ. την ημέρα", lines[4]);
        Assert.Equal("Η περίοδος διαρκεί 14 Σεπ 2026 έως 18 Ιουν 2027", lines[5]);
        Assert.Equal("σε καμία ημέρα ακόμη", RulesSummary.Days([], TestCulture.Greek));
        Assert.Equal("κάθε 5 λεπτά", RulesSummary.Slot(5, TestCulture.Greek));
        foreach (int slot in OrganizationRulesDefaults.SlotChoices)
        {
            Assert.Matches(@"\p{IsGreek}", RulesSummary.Slot(slot, TestCulture.Greek));
            Assert.DoesNotMatch(@"\p{IsGreek}", RulesSummary.Slot(slot, TestCulture.English));
        }
        // English as it always read (RulesSummaryTests), "Sep" included.
        Assert.Equal("Term runs 14 Sep 2026 to 18 Jun 2027", string.Concat(RulesSummary.Lines(rules, TestCulture.English)[5] is var l ? l.Before + l.Strong + l.After : ""));
        Assert.Equal("No teacher teaches more than 6 h a day", string.Concat(RulesSummary.Lines(rules, TestCulture.English)[4] is var t ? t.Before + t.Strong + t.After : ""));
        Assert.NotEqual("Summary.Classes", ClientWords.Get<ClientRules>("Summary.Classes", TestCulture.Greek));
    }

    // A course outside the rules says so in the admin's language, with the rules' numbers.
    [Fact]
    public void ACourseOutsideTheRules_IsWordedInTheGivenLanguage()
    {
        var rules = new OrganizationRules { MinSessionMinutes = 45, MaxSessionMinutes = 180, SlotMinutes = 15, MinSessionsPerWeek = 1, MaxSessionsPerWeek = 3 };
        Assert.Equal("Sessions must last between 45 min and 3 h (see Rules).", CourseRules.LengthProblem(30, rules));
        Assert.Equal("Οι ώρες μαθήματος πρέπει να διαρκούν από 45 λεπ. έως 3 ώ. (δείτε τους κανόνες).", CourseRules.LengthProblem(30, rules, TestCulture.Greek));
        Assert.Equal("Η διάρκεια πρέπει να είναι πολλαπλάσιο των 15 λεπτών (δείτε τους κανόνες).", CourseRules.LengthProblem(50, rules, TestCulture.Greek));
        Assert.Equal("Γράψτε από 1 έως 3 ώρες μαθήματος την εβδομάδα (δείτε τους κανόνες).", CourseRules.FrequencyProblem(5, rules, TestCulture.Greek));
    }
}
