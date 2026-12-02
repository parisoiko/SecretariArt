using Bunit;
using Microsoft.AspNetCore.Components;

namespace SecretariArt.Tests.Components;

// The base for the WebAssembly islands' tests: renders each one as it runs once .NET has started in the browser. The
// islands read RendererInfo (data-live, the copy button's disabled), and bUnit insists that a test says what it is.
public abstract class WebAssemblyIslandTest : BunitContext
{
    protected WebAssemblyIslandTest() => SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
}
