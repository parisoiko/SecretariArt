using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

// The browser side's start-up: the .NET runtime loads in the page, then runs this. The components need little but
// what the page gives them: their own words (Resources/), in the page's language. site.js starts Blazor with the
// culture of <html lang>, so CultureInfo.CurrentUICulture here is the page's, and IStringLocalizer reads it.
var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddLocalization();
// "Now" and waits (CopyLinkButton's two seconds), as on the server: tests put their own clock in.
builder.Services.AddSingleton(TimeProvider.System);
await builder.Build().RunAsync();
