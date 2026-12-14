using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace SecretariArt.Tests.Components;

// The base for the WebAssembly islands' tests: renders each one as it runs once .NET has started in the browser. The
// islands read RendererInfo (data-live, the copy button's disabled), and bUnit insists that a test says what it is.
public abstract class WebAssemblyIslandTest : BunitContext
{
    // Islands read their words through IStringLocalizer (Resources/ in the client project), as in the browser.
    protected WebAssemblyIslandTest()
    {
        Services.AddLocalization();
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }
}
