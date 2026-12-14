using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using SecretariArt.Client.Members;

namespace SecretariArt.Tests.Components;

// "Copy invite link" on Members (step 20, WebAssembly). bUnit's JavaScript stand-in is strict: any call the test
// hasn't planned fails the test, so these also pin down exactly what the button asks of the browser.
public class CopyLinkButtonTests : BunitContext
{
    private const string Link = "https://secretariart.example/join/ATHENS26";

    // Its words come from Resources/MembersText (Greek milestone), as in the browser.
    // Its two seconds of "Link copied" run on this clock, which only moves when the test moves it: no real waiting,
    // so a busy machine can't make the label change back before the test has read it.
    private readonly ManualClock _clock = new();

    public CopyLinkButtonTests()
    {
        Services.AddLocalization();
        Services.AddSingleton<TimeProvider>(_clock);
    }

    private IRenderedComponent<CopyLinkButton> Render(bool interactive = true)
    {
        // In the page it runs in WebAssembly; until then (the server's first paint) the button is off.
        SetRendererInfo(new RendererInfo("WebAssembly", interactive));
        return Render<CopyLinkButton>(p => p.Add(c => c.Link, Link));
    }

    private static string Label(IRenderedComponent<CopyLinkButton> cut) => cut.Find("button span").TextContent;

    [Fact]
    public void BeforeItRunsInTheBrowser_TheButtonIsOff()
    {
        IRenderedComponent<CopyLinkButton> cut = Render(interactive: false);

        Assert.True(cut.Find("button").HasAttribute("disabled"));
    }

    [Fact]
    public void Copying_WritesTheLinkToTheClipboard_AndSaysSo_ThenGoesBack()
    {
        JSInterop.SetupVoid("navigator.clipboard.writeText", Link).SetVoidResult();
        IRenderedComponent<CopyLinkButton> cut = Render();
        Assert.False(cut.Find("button").HasAttribute("disabled"));
        Assert.Equal("Copy invite link", Label(cut));

        cut.Find("button").Click();

        JSInterop.VerifyInvoke("navigator.clipboard.writeText");
        Assert.Equal("Link copied", Label(cut));
        // Still so just before two seconds, then as before.
        _clock.Advance(TimeSpan.FromMilliseconds(1999));
        Assert.Equal("Link copied", Label(cut));
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        cut.WaitForAssertion(() => Assert.Equal("Copy invite link", Label(cut)));
    }

    // In a Greek page the island starts in el-GR (site.js passes <html lang>), and reads its Greek words.
    [Fact]
    public void InGreek_ItSpeaksGreek()
    {
        JSInterop.SetupVoid("navigator.clipboard.writeText", Link).SetVoidResult();
        IRenderedComponent<CopyLinkButton> cut = TestCulture.In(TestCulture.Greek, () =>
        {
            IRenderedComponent<CopyLinkButton> rendered = Render();
            Assert.Equal("Αντιγραφή συνδέσμου πρόσκλησης", Label(rendered));
            rendered.Find("button").Click();
            return rendered;
        });

        Assert.Equal("Ο σύνδεσμος αντιγράφηκε", Label(cut));
    }

    [Fact]
    public void WithoutAClipboard_ItOffersTheLinkToCopyByHand()
    {
        JSInterop.SetupVoid("navigator.clipboard.writeText", Link).SetException(new JSException("Write permission denied."));
        var prompt = JSInterop.Setup<string?>("prompt", "Copy this invite link:", Link);
        prompt.SetResult(null);
        IRenderedComponent<CopyLinkButton> cut = Render();

        cut.Find("button").Click();

        prompt.VerifyInvoke("prompt");
        // Nothing was copied, so it doesn't say so.
        Assert.Equal("Copy invite link", Label(cut));
    }
}
