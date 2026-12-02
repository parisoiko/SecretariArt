using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

// The browser side's start-up: the .NET runtime loads in the page, then runs this. There are no services to add:
// the components here only need what the page gives them.
var builder = WebAssemblyHostBuilder.CreateDefault(args);
await builder.Build().RunAsync();
