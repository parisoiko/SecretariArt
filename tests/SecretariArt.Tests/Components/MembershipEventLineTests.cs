using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Components.Shared;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Services;

namespace SecretariArt.Tests.Components;

// Membership history, step 4: one event worded when shown, in English and in Greek (the history page, and step 5's
// Member changes, render it statically on the server).
public class MembershipEventLineTests : BunitContext
{
    private const string Person = "person-id", Admin = "admin-id", Reader = "reader-id";

    // 14 Oct 2026, 07:12 UTC = 10:12 in Athens (summer time).
    private static readonly DateTime At = new(2026, 10, 14, 7, 12, 0, DateTimeKind.Utc);

    public MembershipEventLineTests() => Services.AddLocalization();

    private static MembershipHistoryEntry Entry(MembershipEventKind kind, MembershipRole role = MembershipRole.Teacher,
        string? byId = Admin, string? byName = "Eleni Papadopoulou", string? reason = null) =>
        new(1, Person, role, kind, At, byId, byName, reason, FromBefore: false);

    // What it says, as a reader hears it (the separator dot is hidden from screen readers, but shown).
    private (string What, string Meta, string? Reason) Render(MembershipHistoryEntry entry, CultureInfo culture) =>
        TestCulture.In(culture, () =>
        {
            var cut = Render<MembershipEventLine>(p => p.Add(c => c.Event, entry).Add(c => c.Me, Reader));
            string Squeeze(string s) => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return (Squeeze(cut.Find(".history-what").TextContent), Squeeze(cut.Find(".history-meta").TextContent),
                cut.FindAll(".history-reason").SingleOrDefault()?.TextContent);
        });

    private static string When(CultureInfo culture) => DisplayNames.DayMonthYearTime(At.ToSchoolTime(), culture);

    public static TheoryData<MembershipEventKind, MembershipRole, string, string> Sentences => new()
    {
        { MembershipEventKind.Asked, MembershipRole.Student, "Asked to join as a student", "Ζήτησε εγγραφή ως «Σπουδαστής»" },
        { MembershipEventKind.AskedAgainAfterTurnDown, MembershipRole.Teacher, "Asked again to join as a teacher, after being turned down", "Ζήτησε ξανά εγγραφή ως «Εκπαιδευτικός», μετά από απόρριψη" },
        { MembershipEventKind.AskedAgainAfterRemoval, MembershipRole.Student, "Asked again to join as a student, after being removed", "Ζήτησε ξανά εγγραφή ως «Σπουδαστής», μετά από αφαίρεση" },
        { MembershipEventKind.Approved, MembershipRole.Teacher, "Approved as a teacher", "Εγκρίθηκε ως «Εκπαιδευτικός»" },
        { MembershipEventKind.TurnedDown, MembershipRole.Student, "Request to join as a student turned down", "Απορρίφθηκε το αίτημα εγγραφής ως «Σπουδαστής»" },
        { MembershipEventKind.Removed, MembershipRole.Teacher, "Removed as a teacher", "Αφαιρέθηκε ως «Εκπαιδευτικός»" },
        { MembershipEventKind.MadeAdmin, MembershipRole.Admin, "Made an admin", "Ανατέθηκε ο ρόλος «Διαχειριστής»" },
        { MembershipEventKind.FirstAdmin, MembershipRole.Admin, "Made the first admin", "Ορίστηκε πρώτος διαχειριστής της σχολής" },
    };

    [Theory]
    [MemberData(nameof(Sentences))]
    public void EveryKind_IsWorded_InBothLanguages(MembershipEventKind kind, MembershipRole role, string english, string greek)
    {
        Assert.Equal(english, Render(Entry(kind, role), TestCulture.English).What);
        Assert.Equal(greek, Render(Entry(kind, role), TestCulture.Greek).What);
    }

    // The theory above covers every kind there is: a new kind fails here until it's worded and listed.
    [Fact]
    public void TheSentences_CoverEveryKind() =>
        Assert.Equal(Enum.GetValues<MembershipEventKind>().Order(), Sentences.Select(row => (MembershipEventKind)row[0]).Order());

    // And every kind has its words in both resource files (not the key itself, not the English in Greek).
    [Fact]
    public void EveryKind_HasWords_InBothLanguages()
    {
        foreach (string key in Enum.GetValues<MembershipEventKind>().Select(k => $"History.Kind.{k}").Append("History.Kind.RemovedThemselves"))
        {
            string english = ResourceText.Get<AdminText>(key, TestCulture.English);
            string greek = ResourceText.Get<AdminText>(key, TestCulture.Greek);
            Assert.False(string.IsNullOrWhiteSpace(english) || english == key, $"{key}: no English");
            Assert.False(string.IsNullOrWhiteSpace(greek) || greek == key || greek == english, $"{key}: no Greek");
        }
    }

    [Fact]
    public void ADecision_NamesTheAdmin_ByTheirName_OrYou()
    {
        Assert.Equal($"{When(TestCulture.English)} · by Eleni Papadopoulou", Render(Entry(MembershipEventKind.Approved), TestCulture.English).Meta);
        Assert.Equal($"{When(TestCulture.Greek)} · από τη διαχείριση (Eleni Papadopoulou)", Render(Entry(MembershipEventKind.Approved), TestCulture.Greek).Meta);

        MembershipHistoryEntry mine = Entry(MembershipEventKind.Removed, byId: Reader, byName: "Reader Admin");
        Assert.Equal($"{When(TestCulture.English)} · by you", Render(mine, TestCulture.English).Meta);
        Assert.Equal($"{When(TestCulture.Greek)} · από εσάς", Render(mine, TestCulture.Greek).Meta);
    }

    [Fact]
    public void TheAdminsName_IsMarkedWithItsOwnLanguage()
    {
        var cut = Render<MembershipEventLine>(p => p.Add(c => c.Event, Entry(MembershipEventKind.Approved, byName: "Ελένη Παπαδοπούλου")));
        Assert.Equal("el", cut.Find(".history-meta span[lang]").GetAttribute("lang"));
    }

    [Fact]
    public void TheFirstAdmin_NamesNobodyFromThePlatform()
    {
        MembershipHistoryEntry first = Entry(MembershipEventKind.FirstAdmin, MembershipRole.Admin, byId: null, byName: null);
        Assert.Equal($"{When(TestCulture.English)} · when SecretariArt approved the school", Render(first, TestCulture.English).Meta);
        Assert.Equal($"{When(TestCulture.Greek)} · όταν το SecretariArt ενέκρινε τη σχολή", Render(first, TestCulture.Greek).Meta);
    }

    // Even with someone recorded (it never should be), the first admin names nobody: platform staff stay unnamed.
    [Fact]
    public void TheFirstAdmin_NamesNobody_EvenWithSomeoneRecorded()
    {
        MembershipHistoryEntry first = Entry(MembershipEventKind.FirstAdmin, MembershipRole.Admin, byId: "platform-id", byName: "Platform Admin");
        Assert.Equal($"{When(TestCulture.English)} · when SecretariArt approved the school", Render(first, TestCulture.English).Meta);
        first = first with { ById = Reader };
        Assert.Equal($"{When(TestCulture.Greek)} · όταν το SecretariArt ενέκρινε τη σχολή", Render(first, TestCulture.Greek).Meta);
    }

    [Fact]
    public void AskingAndRemovingThemselves_NameNobodyElse()
    {
        Assert.Equal(When(TestCulture.English), Render(Entry(MembershipEventKind.Asked, byId: Person, byName: "Petros Kostas"), TestCulture.English).Meta);

        MembershipHistoryEntry left = Entry(MembershipEventKind.Removed, byId: Person, byName: "Petros Kostas");
        var (what, meta, _) = Render(left, TestCulture.English);
        Assert.Equal(("Removed themselves as a teacher", When(TestCulture.English)), (what, meta));
        (what, meta, _) = Render(left, TestCulture.Greek);
        Assert.Equal(("Αποχώρησε ως «Εκπαιδευτικός»", When(TestCulture.Greek)), (what, meta));
    }

    // Filled in from old rows, with nobody recorded as deciding: just when.
    [Fact]
    public void AnOldDecision_WithNobodyRecorded_SaysOnlyWhen() =>
        Assert.Equal(When(TestCulture.English), Render(Entry(MembershipEventKind.Approved, byId: null, byName: null), TestCulture.English).Meta);

    [Fact]
    public void ATurnDown_ShowsItsReason_AsPlainText()
    {
        var cut = Render<MembershipEventLine>(p => p.Add(c => c.Event,
            Entry(MembershipEventKind.TurnedDown, reason: "<b>Full</b> & <script>x()</script>")));
        Assert.Equal("Reason: “<b>Full</b> & <script>x()</script>”", cut.Find(".history-reason").TextContent);
        Assert.Empty(cut.FindAll(".history-reason b, .history-reason script"));
        Assert.Contains("&lt;b&gt;Full&lt;/b&gt; &amp; &lt;script&gt;", cut.Markup);

        Assert.Equal("Αιτιολογία: «<b>Full</b> & <script>x()</script>»", Render(Entry(MembershipEventKind.TurnedDown, reason: "<b>Full</b> & <script>x()</script>"), TestCulture.Greek).Reason);
    }
}
