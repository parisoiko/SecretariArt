using Bunit;
using SecretariArt.Client.Rules;

namespace SecretariArt.Tests.Components;

// The Rules form's fields and "In short" (step 19, WebAssembly): rendered with bUnit, which runs the component in memory
// and lets the test type into it, as the browser would, without a browser.
public class RulesFieldsTests : WebAssemblyIslandTest
{
    private static RulesState Saved() => new()
    {
        Days = ["Monday", "Tuesday", "Wednesday"], DayStarts = "10:00", DayEnds = "22:00", SlotMinutes = 15,
        MinSessionMinutes = 45, MaxSessionMinutes = 90, MinSessionsPerWeek = 1, MaxSessionsPerWeek = 3,
        BreakBetweenSessionsMinutes = 10,
    };

    private IRenderedComponent<RulesFields> Render(RulesState state, Dictionary<string, string>? errors = null) =>
        Render<RulesFields>(p => p
            .Add(c => c.State, state)
            .Add(c => c.SlotChoices, [5, 10, 15, 30, 60])
            .Add(c => c.Errors, errors ?? [])
            .Add(c => c.Saved, true));

    private static string Summary(IRenderedComponent<RulesFields> cut) => cut.Find(".summary-list").TextContent;

    [Fact]
    public void Typing_ChangesTheSummaryAndTheDayBar()
    {
        IRenderedComponent<RulesFields> cut = Render(Saved());
        Assert.Contains("Mon–Wed, 10:00 to 22:00", Summary(cut));
        string bar = cut.Find(".day-bar-fill").GetAttribute("style")!;

        cut.Find("#day-starts").Input("08:00");
        cut.Find("input[value=Thursday]").Change(true);
        cut.Find("#max-session").Input("120");
        cut.Find("#hours").Input("4");

        string summary = Summary(cut);
        Assert.Contains("Mon–Thu, 08:00 to 22:00", summary);
        Assert.Contains("45 min to 2 h", summary);
        Assert.Contains("No teacher teaches more than 4 h a day", summary);
        // 08:00 is 480 minutes, a third of the day: the bar starts further left and is longer.
        Assert.NotEqual(bar, cut.Find(".day-bar-fill").GetAttribute("style"));
        Assert.Equal("left: 33.33%; width: 58.33%", cut.Find(".day-bar-fill").GetAttribute("style"));
    }

    [Fact]
    public void Unticking_ADay_TakesItOutOfTheSummary()
    {
        IRenderedComponent<RulesFields> cut = Render(Saved());

        cut.Find("input[value=Tuesday]").Change(false);

        Assert.Contains("Classes Mon, Wed, 10:00", Summary(cut));
    }

    [Fact]
    public void Messages_HaveTheirIds_AndTheFieldsNameThem()
    {
        IRenderedComponent<RulesFields> cut = Render(Saved(), new()
        {
            ["DayStarts"] = "The day must start before it ends.",
            ["Days"] = "Choose at least one teaching day.",
        });

        var starts = cut.Find("#day-starts");
        Assert.Equal("true", starts.GetAttribute("aria-invalid"));
        Assert.Equal("day-starts-error", starts.GetAttribute("aria-describedby"));
        var message = cut.Find("#day-starts-error");
        Assert.Equal("The day must start before it ends.", message.TextContent);
        Assert.Contains("invalid-feedback", message.ClassList);

        // Every day box names the group's one message.
        foreach (var box in cut.FindAll("input[name='Input.Days']"))
        {
            Assert.Equal("true", box.GetAttribute("aria-invalid"));
            Assert.Equal("days-error", box.GetAttribute("aria-describedby"));
        }
        Assert.Equal("Choose at least one teaching day.", cut.Find("#days-error").TextContent);

        // A field without a message still names its (empty) message element, and isn't marked invalid.
        var ends = cut.Find("#day-ends");
        Assert.False(ends.HasAttribute("aria-invalid"));
        Assert.Equal("day-ends-error", ends.GetAttribute("aria-describedby"));
        Assert.Equal("", cut.Find("#day-ends-error").TextContent);
        Assert.False(cut.Find("#day-ends-error").HasAttribute("class"));
    }

    [Fact]
    public void EveryDescribedById_IsOnThePage()
    {
        IRenderedComponent<RulesFields> cut = Render(Saved());

        foreach (var field in cut.FindAll("[aria-describedby]"))
        {
            foreach (string id in field.GetAttribute("aria-describedby")!.Split(' '))
            {
                Assert.Single(cut.FindAll($"#{id}"));
            }
        }
    }
}
