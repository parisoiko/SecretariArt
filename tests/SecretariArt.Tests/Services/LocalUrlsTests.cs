using SecretariArt.Extensions;

namespace SecretariArt.Tests.Services;

// returnUrl is only followed inside the site, by the same rule as MVC's Url.IsLocalUrl: browsers read "//host",
// "/\host" and, as they drop tabs and line breaks, "/\t/host" as another site (security review, milestone 8).
public class LocalUrlsTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("~/")]
    [InlineData("/schedule")]
    [InlineData("/join/ATHENS26?x=1#top")]
    [InlineData("~/payments")]
    public void PathsOnThisSite_AreLocal(string url) => Assert.True(LocalUrls.IsLocal(url));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://evil.example")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("\\\\evil.example")]
    [InlineData("/\t/evil.example")]
    [InlineData("/\n/evil.example")]
    [InlineData("/\r\n/evil.example")]
    [InlineData("/ok\u0000")]
    [InlineData("~/\t/evil.example")]
    [InlineData("~//evil.example")]
    [InlineData("~/\\evil.example")]
    [InlineData("\t//evil.example")]
    public void AnythingABrowserCouldReadAsAnotherSite_IsNot(string? url)
    {
        Assert.False(LocalUrls.IsLocal(url));
        Assert.Equal("/", LocalUrls.OrHome(url));
    }
}
