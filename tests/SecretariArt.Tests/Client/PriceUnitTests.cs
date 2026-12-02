using SecretariArt.Client.Payments;
using SecretariArt.Models;

namespace SecretariArt.Tests.Client;

// The Prices island (step 21) works out the price box from the posted CoursePricing name, as text: the browser can't
// see the server's enum. The same code writes the server's first paint.
public class PriceUnitTests
{
    [Theory]
    [InlineData(nameof(CoursePricing.PerClass), "a class")]
    [InlineData(nameof(CoursePricing.Monthly), "a month")]
    [InlineData(nameof(CoursePricing.NotSet), "a month")]
    public void TheUnit_IsAClassOnlyForPerClassCourses(string pricing, string unit) =>
        Assert.Equal(unit, PriceUnit.For(pricing));

    [Theory]
    [InlineData(nameof(CoursePricing.NotSet), true)]
    [InlineData(nameof(CoursePricing.Monthly), false)]
    [InlineData(nameof(CoursePricing.PerClass), false)]
    public void TheBox_IsOffOnlyWithNoWayToPay(string pricing, bool off) =>
        Assert.Equal(off, PriceUnit.IsOff(pricing));

    // The island's names are the enum's names, which the form posts and the page binds back to CoursePricing.
    [Fact]
    public void TheNames_MatchTheServersEnum()
    {
        Assert.Equal(nameof(CoursePricing.NotSet), PriceUnit.NotSet);
        Assert.Equal(nameof(CoursePricing.PerClass), PriceUnit.PerClass);
    }
}
