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

    // B6: a removal's message links to each course needing a teacher. With long Greek names (two bytes a letter) the
    // cookie still fits a browser's 4 KB: texts are cut, and links over the budget are counted instead of kept.
    [Fact]
    public void ManyLongGreekLinks_KeepTheCookieUnder4KB_AndCountWhatIsLeftOut()
    {
        string greek = string.Concat(Enumerable.Repeat("Θεατρικό Εργαστήρι Αυτοσχεδιασμού ", 10));
        var links = Enumerable.Range(1, 20)
            .Select(i => new FlashLink($"{greek}{i}", $"/admin/1/courses/{100000 + i}")).ToList();
        links.Add(new FlashLink("Elsewhere", "https://example.com/"));
        var post = new DefaultHttpContext();

        flash.Success(post, $"Ελευθερία Παπαδοπούλου-Χατζηγεωργίου is no longer a teacher here. {greek}", links);

        string[] cookies = post.Response.Headers.SetCookie.ToArray()!;
        Assert.Single(cookies);
        Assert.True(cookies[0].Length < 4000, $"The cookie is {cookies[0].Length} characters.");
        HttpContext page = NextRequest(post);
        IReadOnlyList<FlashLink> kept = flash.TakeLinks(page);
        Assert.NotEmpty(kept);
        Assert.All(kept, l => Assert.True(l.Text.Length <= FlashMessageService.MaxLinkTextLength));
        // Every link to this site is either shown or counted; the other site's is dropped.
        Assert.Equal(20, kept.Count + flash.TakeMoreLinks(page));
        Assert.True(flash.TakeMoreLinks(page) > 0);
        Assert.StartsWith("Ελευθερία", flash.Take(page).Message);
    }

    [Fact]
    public void ACookieThatWasTamperedWith_ShowsNothing()
    {
        var page = new DefaultHttpContext();
        page.Request.Headers.Cookie = ".SecretariArt.Flash=not-what-we-wrote";
        Assert.Equal((null, null), flash.Take(page));
    }
}
