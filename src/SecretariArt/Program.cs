using SecretariArt.Data;
using SecretariArt.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSecretariArtData(builder.Configuration);
builder.Services.AddSecretariArtIdentity();
builder.Services.AddSecretariArtServices(builder.Configuration);
builder.Services.AddSecretariArtRateLimiting(builder.Configuration);
builder.Services.AddSecretariArtHosting(builder.Configuration);

var app = builder.Build();

// First, so everything after sees the visitor's address and scheme, not the proxy's.
app.UseSecretariArtForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error/500");
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseSecurityHeaders(app.Environment);

// The request's language (cookie, then the browser's languages, then English), before the error pages: a 404 or 429
// page is in the visitor's language too.
app.UseSecretariArtLocalization();

app.UseSecretariArtErrorPages();

app.UseRouting();
app.UseAuthentication();
// After authentication, so limits can be per signed-in person. Static files are endpoints that opt out (below).
app.UseRateLimiter();
// Loads the navigation for error pages before they render (see the method for why): needs the signed-in user, and
// after the rate limiter, so a refused request costs no database queries.
app.UseErrorPageNavigation();
app.UseAuthorization();
// Every form post carries an anti-forgery token; this checks it. Blazor pages refuse a bad one by themselves, and the
// endpoints through RequireAntiforgeryToken() (Extensions/AntiforgeryEndpoints.cs).
app.UseAntiforgery();

// wwwroot and the WebAssembly files (_framework), as endpoints: served compressed (the .br/.gz made at publish),
// with ETags, and cached for good when the address carries a fingerprint (@Assets["…"] in App.razor). Anyone may
// fetch them (the sign-in page needs its CSS), and they don't count towards the rate limits: a page with a
// WebAssembly island loads dozens of files. Before AddInteractiveWebAssemblyRenderMode, which looks for them.
// appsettings.json sets DisableStaticAssetNotFoundRuntimeFallback: in Development the framework otherwise adds a
// catch-all GET route for files added while running, and a GET to a form-only address (/account/logout) then gets 404
// instead of 405 (QA, B5).
app.MapStaticAssets().AllowAnonymous().DisableRateLimiting();
app.MapSecretariArtHealthChecks();
app.MapAccountEndpoints();
app.MapMemberEndpoints();
app.MapCourseEndpoints();
app.MapEnrolmentEndpoints();
app.MapPaymentEndpoints();
app.MapMyScheduleEndpoints();
app.MapCalendarFeedEndpoints();
app.MapEmailEndpoints();
app.MapLanguageEndpoints();
// The Blazor pages (Components/). Since step 17 they are the whole front end; the endpoints above answer the small
// forms that several pages share.
app.MapRazorComponents<SecretariArt.Components.App>()
    // Islands marked @rendermode InteractiveServer: their SignalR endpoint (/_blazor).
    .AddInteractiveServerRenderMode()
    // Islands marked InteractiveWebAssembly: the .NET runtime and the client project's assembly, served to the
    // browser; AddAdditionalAssemblies tells the server where those components are, to render them first.
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(SecretariArt.Client.Rules.RulesSummary).Assembly);

// Settings first (Email:PublicUrl, Email:Delivery and SMTP, see EmailSettingsValidator): a misconfigured app stops
// here, before it migrates or seeds the database. ValidateOnStart alone would only check when the host starts, after that.
_ = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<SecretariArt.Services.EmailSettings>>().Value;

await DbInitializer.InitializeAsync(app.Services);

app.Run();

// Lets the integration tests start the app in memory (WebApplicationFactory<Program>).
public partial class Program { }
