using Bunit;
using SecretariArt.Client.Payments;

namespace SecretariArt.Tests.Components;

// The payment forms' toggles (step 21, WebAssembly): what shows, what's required and what's switched off as the choices
// change, and that a message is never hidden.
public class PaymentTogglesTests : WebAssemblyIslandTest
{
    // ---- NoShowFields: "Bill students who check in but don't come" and the free-cancellation hours ----

    private IRenderedComponent<NoShowFields> NoShows(bool bill, Dictionary<string, string>? errors = null) =>
        Render<NoShowFields>(p => p
            .Add(c => c.BillNoShows, bill)
            .Add(c => c.CancelHours, "24")
            .Add(c => c.Errors, errors ?? []));

    [Fact]
    public void NoShows_TheHoursFollowTheBox()
    {
        IRenderedComponent<NoShowFields> cut = NoShows(bill: true);
        Assert.False(cut.Find(".cancel-hours").HasAttribute("hidden"));

        cut.Find("#bill-no-shows").Change(false);
        Assert.True(cut.Find(".cancel-hours").HasAttribute("hidden"));
        // Hidden, not removed: the hours are still posted.
        Assert.Equal("24", cut.Find("#cancel-hours").GetAttribute("value"));

        cut.Find("#bill-no-shows").Change(true);
        Assert.False(cut.Find(".cancel-hours").HasAttribute("hidden"));
    }

    [Fact]
    public void NoShows_HoursWithAMessage_StayVisible_EvenUnticked()
    {
        IRenderedComponent<NoShowFields> cut = NoShows(bill: false, new() { ["CancelHours"] = "Enter 0 to 72 hours." });

        Assert.False(cut.Find(".cancel-hours").HasAttribute("hidden"));
        var hours = cut.Find("#cancel-hours");
        Assert.Equal("true", hours.GetAttribute("aria-invalid"));
        Assert.Equal("cancel-hours-error cancel-help", hours.GetAttribute("aria-describedby"));
        Assert.Equal("Enter 0 to 72 hours.", cut.Find("#cancel-hours-error").TextContent);
    }

    // ---- DiscountFields: "Give discount" on a student's page ----

    private IRenderedComponent<DiscountFields> Discount(string? kind = null, Dictionary<string, string>? errors = null) =>
        Render<DiscountFields>(p => p
            .Add(c => c.Named, [new("7", "Siblings (10%)")])
            .Add(c => c.Scopes, [new("all", "Everything"), new("course-5", "Acting")])
            .Add(c => c.Kind, kind)
            .Add(c => c.ReasonMaxLength, 100)
            .Add(c => c.Errors, errors ?? []));

    [Fact]
    public void Discount_PercentAndReason_OnlyForAOneOff()
    {
        IRenderedComponent<DiscountFields> cut = Discount();
        Assert.All(cut.FindAll(".custom-only"), d => Assert.True(d.HasAttribute("hidden")));
        Assert.False(cut.Find("#discount-percent").HasAttribute("required"));
        Assert.False(cut.Find("#discount-reason").HasAttribute("required"));

        cut.Find("#discount-kind").Change(DiscountFields.CustomKind);

        Assert.All(cut.FindAll(".custom-only"), d => Assert.False(d.HasAttribute("hidden")));
        Assert.True(cut.Find("#discount-percent").HasAttribute("required"));
        Assert.True(cut.Find("#discount-reason").HasAttribute("required"));

        cut.Find("#discount-kind").Change("7");

        Assert.All(cut.FindAll(".custom-only"), d => Assert.True(d.HasAttribute("hidden")));
        Assert.False(cut.Find("#discount-percent").HasAttribute("required"));
    }

    [Fact]
    public void Discount_PercentField_IsNamedInWords()
    {
        // A screen reader read just "%" (QA, final M7 run): the label says it in words, the "%" is only for the eye.
        var label = Discount().Find("label[for=discount-percent]");
        Assert.Equal("Percentage off (%)", label.QuerySelector(".visually-hidden")!.TextContent);
        Assert.Equal("true", label.QuerySelector("span:not(.visually-hidden)")!.GetAttribute("aria-hidden"));
    }

    [Fact]
    public void Discount_FieldsWithAMessage_StayVisible()
    {
        // Not a one-off now, but the percentage was refused: its field and message must still show.
        IRenderedComponent<DiscountFields> cut = Discount(kind: "7", new()
        {
            ["Percent"] = "Enter a percentage from 1 to 100.",
            ["Reason"] = "Say why.",
        });

        foreach (string field in new[] { "percent", "reason" })
        {
            var input = cut.Find($"#discount-{field}");
            Assert.False(input.ParentElement!.HasAttribute("hidden"));
            Assert.Equal("true", input.GetAttribute("aria-invalid"));
            Assert.Equal($"discount-{field}-error", input.GetAttribute("aria-describedby"));
        }
        Assert.Equal("Enter a percentage from 1 to 100.", cut.Find("#discount-percent-error").TextContent);
        Assert.Equal("Say why.", cut.Find("#discount-reason-error").TextContent);
    }

    [Fact]
    public void Discount_ARefusedOneOff_IsStillChosen()
    {
        IRenderedComponent<DiscountFields> cut = Discount(kind: DiscountFields.CustomKind);

        Assert.Equal(DiscountFields.CustomKind, cut.Find("#discount-kind").GetAttribute("value"));
        Assert.All(cut.FindAll(".custom-only"), d => Assert.False(d.HasAttribute("hidden")));
    }

    // ---- CoursePrices: the Courses table on Prices ----

    private static readonly List<Choice> Ways =
        [new(PriceUnit.NotSet, "No price yet"), new("Monthly", "Monthly"), new(PriceUnit.PerClass, "Per class")];

    private IRenderedComponent<CoursePrices> Prices(params CoursePriceField[] rows) =>
        Render<CoursePrices>(p => p.Add(c => c.Rows, rows.ToList()).Add(c => c.Options, Ways));

    [Fact]
    public void Prices_TheUnitFollowsHowTheCourseIsPaid()
    {
        IRenderedComponent<CoursePrices> cut = Prices(
            new CoursePriceField { Id = 1, Name = "Acting", Pricing = "Monthly", Price = "45" },
            new CoursePriceField { Id = 2, Name = "Contemporary", Pricing = PriceUnit.PerClass, Price = "12" });
        Assert.Equal("a month", cut.Find("#unit-0").TextContent);
        Assert.Equal("a class", cut.Find("#unit-1").TextContent);

        cut.Find("select[name='Input.Courses[0].Pricing']").Change(PriceUnit.PerClass);

        Assert.Equal("a class", cut.Find("#unit-0").TextContent);
    }

    [Fact]
    public void Prices_NotSet_SwitchesTheBoxOff_AndATypedPriceComesBack()
    {
        IRenderedComponent<CoursePrices> cut = Prices(new CoursePriceField { Id = 1, Name = "Acting", Pricing = "Monthly", Price = "45" });
        Assert.False(cut.Find("#price-0").HasAttribute("disabled"));

        cut.Find("#price-0").Change("52.50");
        cut.Find("select[name='Input.Courses[0].Pricing']").Change(PriceUnit.NotSet);

        Assert.True(cut.Find("#price-0").HasAttribute("disabled"));
        Assert.Equal("52.50", cut.Find("#price-0").GetAttribute("value"));

        cut.Find("select[name='Input.Courses[0].Pricing']").Change("Monthly");

        Assert.False(cut.Find("#price-0").HasAttribute("disabled"));
        Assert.Equal("52.50", cut.Find("#price-0").GetAttribute("value"));
        Assert.Equal("a month", cut.Find("#unit-0").TextContent);
    }
}
