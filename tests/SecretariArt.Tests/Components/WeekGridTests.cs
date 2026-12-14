using Bunit;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Components.Shared;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Components;

// The week grid's blocks show less text the shorter they are (site.css reads the size class). A 45-minute block has
// room for two lines: it shows the group and "teacher · room", not the time (QA, B19). The time stays in the markup
// (hidden visually, still read out) and in the hover text.
public class WeekGridTests : BunitContext
{
    public WeekGridTests() => Services.AddLocalization();

    private static WeekBlock Block(int minutes) => new(
        DayOfWeek.Monday, new TimeOnly(10, 0), new TimeOnly(10, 0).AddMinutes(minutes), $"Solfège · {minutes}",
        "Teacher: Ελένη Βασιλείου", "Theory Room", Url: null, Compact: "Ελένη · Theory Room");

    [Theory]
    [InlineData(30, "tiny")]
    [InlineData(34, "tiny")]
    [InlineData(35, "short")]
    [InlineData(45, "short")]
    [InlineData(59, "short")]
    [InlineData(60, "medium")]
    [InlineData(90, "compact")]
    [InlineData(119, "compact")]
    public void BlocksAreSizedByTheirLength(int minutes, string size)
    {
        Assert.Equal($" {size}", Block(minutes).SizeClass);
    }

    [Theory]
    [InlineData(120)]
    [InlineData(180)]
    public void TwoHoursOrMore_ShowEverything(int minutes)
    {
        Assert.Equal("", Block(minutes).SizeClass);
    }

    [Fact]
    public void AShortBlock_KeepsItsTimeAndDetailLine_InTheMarkup()
    {
        WeekBlock block = Block(45);
        var cut = Render<WeekGrid>(p => p.Add(c => c.Grid,
            WeekGridModel.Fit([block], [DayOfWeek.Monday], new TimeOnly(9, 0), new TimeOnly(12, 0), "Week")));

        var shown = cut.Find(".week-grid .week-block");
        Assert.Contains("short", shown.ClassList);
        Assert.Equal("10:00–10:45", shown.QuerySelector(".wb-time")!.TextContent);
        Assert.Equal("Ελένη · Theory Room", shown.QuerySelector(".wb-both")!.TextContent);
        Assert.Contains("10:00–10:45", shown.GetAttribute("title"));
    }

    // Greek step 3: days by name in the page's language (the grid's columns and the phone's list), and what a screen
    // reader hears before a clashing class. The class's own words stay as given.
    [Fact]
    public void InGreek_TheDaysAndTheClashNote_AreGreek()
    {
        var clash = new WeekBlock(DayOfWeek.Tuesday, new TimeOnly(18, 0), new TimeOnly(19, 30), "Acting I · διδασκαλία", "Athens Drama School",
            "Τμήμα A · Studio 1", Url: null, Alert: "Συγκρούεται με ώρα του μαθήματος Ballet στη σχολή Patras Dance Studio (18:00–19:30).");
        var grid = WeekGridModel.Fit([clash, Block(120)], [], new TimeOnly(9, 0), new TimeOnly(20, 0), "Η εβδομάδα μου");

        var cut = TestCulture.In(TestCulture.Greek, () => Render<WeekGrid>(p => p.Add(c => c.Grid, grid)));

        Assert.Equal(["Δευτέρα", "Τρίτη"], cut.FindAll(".week-day-name").Select(d => d.TextContent));
        Assert.Equal(["Δευτέρα", "Τρίτη"], cut.FindAll(".agenda-day").Select(d => d.TextContent));
        Assert.Contains("Σύγκρουση:", cut.Find(".week-block.clash .wb-title .visually-hidden").TextContent);
        Assert.DoesNotMatch("Clash|Monday|Tuesday", cut.Markup);
    }

    // Greek step 8: an empty week whose page gave no words of its own says so in the page's language (Week.Nothing),
    // never a fixed English default.
    [Theory]
    [InlineData("en-GB", "Nothing this week.")]
    [InlineData("el-GR", "Τίποτα αυτή την εβδομάδα.")]
    public void AnEmptyWeek_WithoutItsOwnWords_SaysNothingThisWeek_InThePagesLanguage(string culture, string text)
    {
        var grid = WeekGridModel.Fit([], [DayOfWeek.Monday], new TimeOnly(9, 0), new TimeOnly(12, 0), "Week");
        Assert.Null(grid.EmptyText);

        var cut = TestCulture.In(System.Globalization.CultureInfo.GetCultureInfo(culture), () => Render<WeekGrid>(p => p.Add(c => c.Grid, grid)));

        Assert.Equal(text, cut.Find(".empty-state p").TextContent);
    }
}
