using System.Net;

namespace SecretariArt.Tests.Integration;

[Collection(IntegrationTests.Name)]
public class HostingTests(SecretariArtFactory factory)
{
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

    // Error pages are a Blazor page (Components/Pages/Error.razor), reached by re-executing the failed request.
    [Fact]
    public async Task ErrorPages_ShowTheFriendlyPage_ForVisitorsAndSignedInPeople()
    {
        HttpResponseMessage visitor = await factory.CreateBrowser().GetAsync("/error/404");
        Assert.Equal(HttpStatusCode.NotFound, visitor.StatusCode);
        Assert.Contains("We couldn&#x27;t find that page", await visitor.Content.ReadAsStringAsync());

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
}
