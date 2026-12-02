using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using SecretariArt.Client.Members;

namespace SecretariArt.Tests.Components;

// "Copy invite link" on Members (step 20, WebAssembly). bUnit's JavaScript stand-in is strict: any call the test
// hasn't planned fails the test, so these also pin down exactly what the button asks of the browser.
public class CopyLinkButtonTests : BunitContext
{
    private const string Link = "https://secretariart.example/join/ATHENS26";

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
        // Two seconds later it reads as before.
        cut.WaitForAssertion(() => Assert.Equal("Copy invite link", Label(cut)), TimeSpan.FromSeconds(5));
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
