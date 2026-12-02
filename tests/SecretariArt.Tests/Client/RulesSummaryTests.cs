using SecretariArt.Client.Rules;

namespace SecretariArt.Tests.Client;

// The Rules summary (step 19) is plain C# in the browser-side project, so it can be tested like any service: the same
// code writes the server's first paint and runs in the browser.
public class RulesSummaryTests
{
    [Theory]
    [InlineData(new string[0], "on no days yet")]
    [InlineData(new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" }, "Mon–Sat")]
    [InlineData(new[] { "Friday", "Monday", "Wednesday" }, "Mon, Wed, Fri")]
    [InlineData(new[] { "Monday", "Tuesday" }, "Mon, Tue")] // two in a row are listed, not a range
    public void Days_ReadAsARangeOrAList(string[] days, string expected) =>
        Assert.Equal(expected, RulesSummary.Days(days));

    [Fact]
    public void Lines_SayWhatTheFormHolds()
    {
        var rules = new RulesState
        {
            Days = ["Monday", "Tuesday", "Wednesday"], DayStarts = "10:00", DayEnds = "22:00", SlotMinutes = 15,
            MinSessionMinutes = 45, MaxSessionMinutes = 90, MinSessionsPerWeek = 1, MaxSessionsPerWeek = 3,
            BreakBetweenSessionsMinutes = 10, TermStarts = "2026-09-14", TermEnds = "2027-06-18",
        };
        string[] lines = RulesSummary.Lines(rules).Select(l => l.Before + l.Strong + l.After).ToArray();

        Assert.Equal("Classes Mon–Wed, 10:00 to 22:00", lines[0]);
        Assert.Equal("Each class lasts 45 min to 1 h 30 min and starts on the quarter hour", lines[1]);
        Assert.Equal("A course meets 1 to 3 times a week", lines[2]);
        Assert.Equal("10 min free in a room between classes", lines[3]);
        Assert.Equal("No daily limit on teaching hours", lines[4]);
        Assert.Equal("Term runs 14 Sep 2026 to 18 Jun 2027", lines[5]); // "Sep", as the server always wrote it (QA, B8)
    }

    [Theory]
    [InlineData("20:30:00", "20:30")] // as a browser may give it
    [InlineData("09:05", "09:05")]
    [InlineData("", "")]
    public void Times_ReadWithoutSeconds(string typed, string expected) => Assert.Equal(expected, RulesSummary.Time(typed));

    [Theory]
    [InlineData("10:00", "22:00", "left: 41.67%; width: 50%")]
    [InlineData("", "", "left: 0%; width: 0%")]
    [InlineData("18:00", "09:00", "left: 75%; width: 0%")] // ends before it starts: no bar, not a negative one
    public void DayBar_PlacesTheTeachingDayOnTwentyFourHours(string starts, string ends, string expected) =>
        Assert.Equal(expected, RulesSummary.DayBarStyle(new RulesState { DayStarts = starts, DayEnds = ends }));
}
