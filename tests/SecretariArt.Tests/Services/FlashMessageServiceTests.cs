using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using SecretariArt.Extensions;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// Step 17: flash messages travel in their own protected cookie, not MVC's TempData.
public class FlashMessageServiceTests
{
    private readonly FlashMessageService flash = new(new EphemeralDataProtectionProvider());

    // The cookie the response sets, sent back by the next request, as a browser would.
    private static HttpContext NextRequest(HttpContext previous)
    {
        string setCookie = previous.Response.Headers.SetCookie.Last()!;
        var next = new DefaultHttpContext();
        next.Request.Headers.Cookie = setCookie.Split(';')[0];
        return next;
    }

    [Fact]
    public void AMessage_SurvivesTheRedirect_AndIsShownOnce()
    {
        var post = new DefaultHttpContext();
        flash.Report(post, ServiceResult.Ok("Saved."));
        flash.Problem(post, "But one thing wasn't.");

        HttpContext page = NextRequest(post);
        Assert.Equal(("Saved.", "But one thing wasn't."), flash.Take(page));
        // Taking it deletes the cookie: an expired one in the response.
        Assert.Contains("expires=Thu, 01 Jan 1970", page.Response.Headers.SetCookie.ToString());
        Assert.Equal((null, null), flash.Take(new DefaultHttpContext()));
    }

    [Fact]
    public void ACookieThatWasTamperedWith_ShowsNothing()
    {
        var page = new DefaultHttpContext();
        page.Request.Headers.Cookie = ".SecretariArt.Flash=not-what-we-wrote";
        Assert.Equal((null, null), flash.Take(page));
    }
}
