using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

[Collection(IntegrationTests.Name)]
public class HostingTests(SecretariArtFactory factory) : IAsyncLifetime
{
    // Tests here pin demo people's languages (SignInReadingAsync saves them on the account): each test puts them
    // back as they were, so the shared database keeps the demo's seeded languages between tests and classes.
    private IDisposable? _languages;

    public Task InitializeAsync()
    {
        _languages = factory.KeepingLanguages();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _languages?.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Health_AnswersWithoutSigningIn_WhenTheDatabaseIsReachable()
    {
        HttpResponseMessage response = await factory.CreateBrowser(followRedirects: false).GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    // A Blazor page for a signed-in person has the app's layout (Components/Layout/MainLayout.razor), and its sign-out
    // form, which posts to the MVC action, carries a token MVC accepts.
    [Fact]
    public async Task BlazorPages_UseTheMainLayout_WhoseSignOutWorks()
    {
        HttpClient eleni = factory.CreateBrowser();
        await eleni.SignInAsync("eleni@demo.secretariart.app");

        string page = await eleni.GetStringAsync("/account/access-denied");
        Assert.Contains("have access to this page", page);
        Assert.Contains("Account menu for Eleni", page);
        Assert.Contains("<a href=\"admin\" class=\"nav-link\">", page);

        // Without the form's token: refused, and still signed in (the shared check in Extensions/AntiforgeryEndpoints.cs).
        HttpResponseMessage forged = await eleni.PostAsync("/account/logout", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Contains("Account menu for Eleni", await eleni.GetStringAsync("/account/access-denied"));

        HttpResponseMessage signedOut = await eleni.SubmitFormAsync("/account/access-denied", "/account/logout", []);
        Assert.Equal("/account/login", signedOut.RequestMessage!.RequestUri!.AbsolutePath);
        // Her browser is signed out: Home sends it to sign in.
        Assert.Equal("/account/login", (await eleni.GetAsync("/")).RequestMessage!.RequestUri!.AbsolutePath);
    }

    // The site's own files are endpoints (MapStaticAssets), which the fallback policy would otherwise close to visitors:
    // the sign-in page must get its CSS and scripts, at their fingerprinted addresses, with the security headers.
    [Fact]
    public async Task StaticFiles_ReachVisitors_AtTheAddressesThePageNames()
    {
        HttpClient visitor = factory.CreateBrowser(followRedirects: false);
        string login = await visitor.GetStringAsync("/account/login");

        string[] files = System.Text.RegularExpressions.Regex.Matches(login, "(?:href|src)=\"((?:css|js|_framework)/[^\"]+)\"")
            .Select(m => m.Groups[1].Value).ToArray();
        Assert.Contains(files, f => f.StartsWith("css/site.") && f.EndsWith(".css") && f != "css/site.css");
        Assert.Contains(files, f => f.StartsWith("js/site.") && f.EndsWith(".js") && f != "js/site.js");
        Assert.Contains(files, f => f.StartsWith("_framework/blazor.web.") && f.EndsWith(".js"));
        foreach (string file in files)
        {
            HttpResponseMessage response = await visitor.GetAsync("/" + file);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{file}: {response.StatusCode}");
            Assert.True(response.Headers.Contains("Content-Security-Policy"), $"{file}: no CSP header");
        }
    }

    // Blazor doesn't wait for async work while it renders an error page for a re-executed request, so MainNav's data is
    // loaded before rendering (ErrorPageExtensions.UseErrorPageNavigation). Without that, the page has no sections or bell.
    [Theory]
    [InlineData("/no-such-page")]
    [InlineData("/error/404")]
    public async Task ErrorPages_HaveTheFullNavigation_ForSignedInPeople(string address)
    {
        // SQLite answers at once, so the work would finish before Blazor moved on even if it didn't wait: here the
        // roles come back later, as they do from SQL Server.
        using WebApplicationFactory<Program> slow = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<CurrentUserMemberships>();
            services.AddScoped<ICurrentUserMemberships>(sp => new SlowMemberships(sp.GetRequiredService<CurrentUserMemberships>()));
        }));
        HttpClient dimitra = slow.CreateClient();
        await dimitra.SignInReadingAsync("dimitra@demo.secretariart.app", Languages.English);

        HttpResponseMessage response = await dimitra.GetAsync(address);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        string page = await response.Content.ReadAsStringAsync();
        Assert.Contains("We couldn&#x27;t find that page", page);
        Assert.Contains("<a href=\"schedule\" class=\"nav-link\">", page);
        Assert.Contains("bell-link", page);
    }

    // Error pages are a Blazor page (Components/Pages/Error.razor), reached by re-executing the failed request.
    [Fact]
    public async Task ErrorPages_ShowTheFriendlyPage_ForVisitorsAndSignedInPeople()
    {
        HttpResponseMessage visitor = await factory.CreateBrowser().GetAsync("/error/404");
        Assert.Equal(HttpStatusCode.NotFound, visitor.StatusCode);
        string visitorPage = await visitor.Content.ReadAsStringAsync();
        Assert.Contains("We couldn&#x27;t find that page", visitorPage);
        // One H1, the page's own: the sign-in layout's tagline is a paragraph here (QA, final M7 run). On the sign-in
        // page, whose card has an H2, the tagline is the H1.
        Assert.Single(Regex.Matches(visitorPage, "<h1"));
        Assert.Contains("<p class=\"auth-tagline\">", visitorPage);
        string login = await factory.CreateBrowser().GetStringAsync("/account/login");
        Assert.Single(Regex.Matches(login, "<h1"));
        Assert.Contains("<h1 class=\"auth-tagline\">", login);

        // Another organisation's classroom: the admin pages answer 404, shown as the same page.
        HttpClient nikos = factory.CreateBrowser();
        await nikos.SignInAsync("nikos@demo.secretariart.app");
        int patras = factory.Query(db => db.Organizations.Single(o => o.Name == "Patras Dance Studio").Id);
        int athensRoom = factory.Query(db => db.Classrooms.First(c => c.Organization!.Name == "Athens Drama School").Id);
        HttpResponseMessage missing = await nikos.GetAsync($"/admin/{patras}/classrooms/{athensRoom}/edit");

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        string page = await missing.Content.ReadAsStringAsync();
        Assert.Contains("We couldn&#x27;t find that page", page);
        Assert.Contains("<title>Not found · SecretariArt</title>", page);

        // A form-only address typed in (a GET to a POST endpoint): the same page, keeping the 405 (QA, B5).
        HttpResponseMessage formOnly = await nikos.GetAsync("/account/logout");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, formOnly.StatusCode);
        Assert.Contains("We couldn&#x27;t find that page", await formOnly.Content.ReadAsStringAsync());
    }

    private sealed class SlowMemberships(ICurrentUserMemberships inner) : ICurrentUserMemberships
    {
        public async Task<IReadOnlyList<Membership>> GetAsync()
        {
            await Task.Delay(200);
            return await inner.GetAsync();
        }

        public async Task<UserRoles> GetRolesAsync()
        {
            await Task.Delay(200);
            return await inner.GetRolesAsync();
        }
    }
}
