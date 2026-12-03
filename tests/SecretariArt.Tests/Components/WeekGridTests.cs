using Bunit;
using SecretariArt.Components.Shared;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Components;

// The week grid's blocks show less text the shorter they are (site.css reads the size class). A 45-minute block has
// room for two lines: it shows the group and "teacher · room", not the time (QA, B19). The time stays in the markup
// (hidden visually, still read out) and in the hover text.
public class WeekGridTests : BunitContext
{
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
}
