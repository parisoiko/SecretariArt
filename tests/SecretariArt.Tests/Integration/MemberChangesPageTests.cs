using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Models;

namespace SecretariArt.Tests.Integration;

// Membership history, step 5: Member changes, the school's whole list (owner, Q6: both this and each person's page).
// Newest first, 50 a page with Newer / Older links, searched by the person's name; plain GETs, so it works without
// JavaScript (this client runs none). For that school's admins only; the school comes from the route only. Events added
// here are for people the test made, dated after everything else so they head the list, and taken away after.
[Collection(IntegrationTests.Name)]
public class MemberChangesPageTests(SecretariArtFactory factory)
{
    private const string Eleni = "eleni@demo.secretariart.app";     // admin, Athens
    private const string Nikos = "nikos@demo.secretariart.app";     // admin, Patras
    private const string Dimitra = "dimitra@demo.secretariart.app"; // teacher Athens, student Patras
    private const string Giorgos = "giorgos@demo.secretariart.app"; // student, Athens

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
    private string Changes => $"/admin/{Athens}/members/changes";
    private string UserId(string email) => factory.Query(db => db.Users.Single(u => u.Email == email).Id);

    private async Task<HttpClient> SignedInAsync(string email)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInAsync(email);
        return browser;
    }

    // The people the rows name, in the page's order.
    private static List<string> Whos(string html) =>
        Regex.Matches(html, "<p class=\"changes-who mb-0\"><a href=\"[^\"]*\"[^>]*>([^<]*)</a>").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();

    private static List<string> Whats(string html) =>
        Regex.Matches(html, "<p class=\"history-what mb-0\">([^<]*)</p>").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();

    // A link on the page, by its words, decoded as the browser would follow it.
    private static string? Link(string html, string words)
    {
        Match match = Regex.Match(html, "<a class=\"[^\"]*\" href=\"([^\"]*)\" rel=\"(?:prev|next)\">\\s*(?:<i[^>]*></i>\\s*)?" + words);
        return match.Success ? "/" + WebUtility.HtmlDecode(match.Groups[1].Value) : null;
    }

    // A new person with a student membership at Athens, and `count` events on it, a minute apart from `from` on: the
    // last one the newest. Returns the person's id and the events' ids.
    private async Task<(string UserId, List<int> Events)> PersonWithEventsAsync(string firstName, int count, DateTime from,
        string? reason = null)
    {
        HttpClient person = factory.CreateBrowser();
        string email = await person.RegisterNewUserAsync(firstName);
        int athens = Athens;
        return factory.Query(db =>
        {
            ApplicationUser user = db.Users.Single(u => u.Email == email);
            var membership = new Membership { UserId = user.Id, OrganizationId = athens, Role = MembershipRole.Student, Status = MembershipStatus.Pending };
            db.Memberships.Add(membership);
            db.SaveChanges();
            var events = Enumerable.Range(0, count).Select(i => new MembershipEvent
            {
                OrganizationId = athens, MembershipId = membership.Id, UserId = user.Id, Role = MembershipRole.Student,
                Kind = reason == null ? MembershipEventKind.Asked : MembershipEventKind.TurnedDown, At = from.AddMinutes(i),
                ById = reason == null ? user.Id : null, Reason = reason,
            }).ToList();
            db.MembershipEvents.AddRange(events);
            db.SaveChanges();
            return (user.Id, events.Select(e => e.Id).ToList());
        });
    }

    private void Forget(List<int> events) => factory.Query(db => db.MembershipEvents.Where(e => events.Contains(e.Id)).ExecuteDelete());

    [Fact]
    public async Task FiftyAPage_NewestFirst_WithOlderAndNewerLinks_ThatWorkWithoutJavaScript()
    {
        DateTime top = factory.UtcNow.AddYears(5);
        (string userId, List<int> events) = await PersonWithEventsAsync("Pagina", 55, top);
        try
        {
            HttpClient eleni = await SignedInAsync(Eleni);
            HttpResponseMessage response = await eleni.GetAsync(Changes);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            string first = await response.Content.ReadAsStringAsync();

            Assert.Equal(50, Whos(first).Count);
            Assert.All(Whos(first), who => Assert.Equal("Pagina Tester", who));
            Assert.Null(Link(first, "Newer"));
            // Each name links to that person's history here.
            Assert.Contains($"<a href=\"admin/{Athens}/members/{userId}/history\"", first);

            string older = Link(first, "Older")!;
            Assert.Matches(@"\?older=\d+-\d+$", older);
            string second = await eleni.GetStringAsync(older);
            // The five left of Pagina's, then the rest of the school: no row of the first page again.
            Assert.Equal(Enumerable.Repeat("Pagina Tester", 5), Whos(second).Take(5));
            Assert.NotEqual("Pagina Tester", Whos(second)[5]);
            Assert.Contains("rel=\"prev\"", second);

            // Back to the newest page, as it was.
            string back = await eleni.GetStringAsync(Link(second, "Newer")!);
            Assert.Equal(Whos(first), Whos(back));
            Assert.Null(Link(back, "Newer"));
        }
        finally
        {
            Forget(events);
        }
    }

    [Fact]
    public async Task SearchingByName_KeepsTheSearch_AcrossPages_AndFindsGreekLetters()
    {
        DateTime top = factory.UtcNow.AddYears(5);
        (string userId, List<int> events) = await PersonWithEventsAsync("Ianthe", 52, top);
        factory.Query(db => db.Users.Where(u => u.Id == userId).ExecuteUpdate(set => set.SetProperty(u => u.FirstName, "Ιάνθη")));
        try
        {
            HttpClient eleni = await SignedInAsync(Eleni);
            string first = await eleni.GetStringAsync($"{Changes}?q={Uri.EscapeDataString("Ιάνθη")}");
            Assert.Equal(50, Whos(first).Count);
            Assert.All(Whos(first), who => Assert.Equal("Ιάνθη Tester", who));
            // The name keeps its own language; the box shows what was searched.
            string text = WebUtility.HtmlDecode(first);
            Assert.Contains("lang=\"el\">Ιάνθη Tester</a>", text);
            Assert.Contains("name=\"q\" value=\"Ιάνθη\"", text);

            string older = Link(first, "Older")!;
            Assert.Contains("q=" + Uri.EscapeDataString("Ιάνθη"), older);
            string second = await eleni.GetStringAsync(older);
            Assert.Equal(["Ιάνθη Tester", "Ιάνθη Tester"], Whos(second));
            Assert.Null(Link(second, "Older"));

            // First and last name, alone or together.
            Assert.Contains("Giorgos", string.Join("|", Whos(await eleni.GetStringAsync($"{Changes}?q=Giorgos"))));
            List<string> byLast = Whos(await eleni.GetStringAsync($"{Changes}?q=Tester"));
            Assert.Contains("Ιάνθη Tester", byLast);
            Assert.Equal(50, Whos(await eleni.GetStringAsync($"{Changes}?q={Uri.EscapeDataString("Ιάνθη Test")}")).Count);
        }
        finally
        {
            Forget(events);
        }
    }

    [Fact]
    public async Task TheSearch_ReadsNamesOnly_NeverTheReason_NorWhoDecided()
    {
        DateTime top = factory.UtcNow.AddYears(5);
        const string reason = "<b>Zanzibar</b> & \"late\"";
        (_, List<int> events) = await PersonWithEventsAsync("Theano", 1, top, reason);
        try
        {
            HttpClient eleni = await SignedInAsync(Eleni);
            string byReason = await eleni.GetStringAsync($"{Changes}?q=Zanzibar");
            Assert.Empty(Whos(byReason));
            Assert.Contains("No changes for anyone matching “<span>Zanzibar</span>”.", WebUtility.HtmlDecode(byReason));
            Assert.Contains($"href=\"admin/{Athens}/members/changes\">Show every change</a>", byReason);
            // A space between the sentence and the link (Razor drops plain whitespace there).
            Assert.Contains("“Zanzibar”. Show every change", Regex.Replace(WebUtility.HtmlDecode(byReason), "<[^>]+>", ""));
            // Eleni decided many of the demo's: searching for her name finds only her own.
            Assert.All(Whos(await eleni.GetStringAsync($"{Changes}?q=Eleni")), who => Assert.StartsWith("Eleni ", who));

            // The reason shows as plain text, encoded, only in its line: no attribute, no island.
            string raw = await eleni.GetStringAsync(Changes);
            Assert.Equal("Theano Tester", Whos(raw)[0]);
            Assert.Contains("&lt;b&gt;Zanzibar&lt;/b&gt; &amp; ", raw);
            Assert.DoesNotContain("<b>Zanzibar</b>", raw);
            Assert.Single(Regex.Matches(raw, "Zanzibar"));
            Assert.DoesNotMatch("=\"[^\"]*Zanzibar", raw);
        }
        finally
        {
            Forget(events);
        }
    }

    [Fact]
    public async Task AnotherSchoolsEvents_NeverShow_SearchedOrNot()
    {
        HttpClient eleni = await SignedInAsync(Eleni);
        string all = await eleni.GetStringAsync(Changes);
        string dimitra = await eleni.GetStringAsync($"{Changes}?q=Dimitra");

        // Her Athens teaching, never her Patras ballet.
        Assert.Contains("Approved as a teacher", Whats(dimitra));
        Assert.DoesNotContain(Whats(dimitra), what => what.Contains("student", StringComparison.Ordinal));
        // Patras's own people never appear at Athens.
        Assert.DoesNotContain(Whos(all), who => who.StartsWith("Nikos", StringComparison.Ordinal) || who.StartsWith("Elena", StringComparison.Ordinal));
        Assert.Empty(Whos(await eleni.GetStringAsync($"{Changes}?q=Nikos")));

        // No address on the page, anyone's.
        Assert.DoesNotContain("@demo.secretariart.app", all);
        Assert.DoesNotContain("@test.example", all);
    }

    [Theory]
    [InlineData("older=abc")]
    [InlineData("older=1-2-3")]
    [InlineData("older=-5-1")]
    [InlineData("older=99999999999999999999-1")]
    [InlineData("newer=1.5-2")]
    [InlineData("older=%2B1-2")]
    [InlineData("older=1-2&newer=x&q=")]   // two numbers, long before anything: nothing older, so the top
    public async Task AnythingButTwoNumbers_StartsAtTheNewest(string query)
    {
        HttpClient eleni = await SignedInAsync(Eleni);
        string top = await eleni.GetStringAsync(Changes);
        HttpResponseMessage response = await eleni.GetAsync($"{Changes}?{query}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string html = await response.Content.ReadAsStringAsync();
        Assert.Equal(Whos(top), Whos(html));
        Assert.Null(Link(html, "Newer"));
    }

    [Fact]
    public async Task ALongSearch_IsCut_NotRefused()
    {
        HttpClient eleni = await SignedInAsync(Eleni);
        HttpResponseMessage response = await eleni.GetAsync($"{Changes}?q={new string('x', 5000)}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string html = await response.Content.ReadAsStringAsync();
        // The box, and the search, hold the first 100 (the address itself is still in the language switch's form).
        Assert.Contains($"name=\"q\" value=\"{new string('x', 100)}\"", html);
        Assert.Contains($"“<span>{new string('x', 100)}</span>”", WebUtility.HtmlDecode(html));
    }

    [Theory]
    [InlineData(Dimitra)]   // a teacher here
    [InlineData(Giorgos)]   // a student here
    [InlineData(Nikos)]     // another school's admin
    public async Task OnlyThisSchoolsAdmins_MayOpenIt(string email)
    {
        HttpClient browser = await SignedInAsync(email);
        HttpResponseMessage response = await browser.GetAsync(Changes);
        Assert.Equal("/account/access-denied", response.RequestMessage!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task AnotherSchoolNamedInTheAddress_IsRefused()
    {
        int patras = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "PATRAS26").Id);
        HttpClient eleni = await SignedInAsync(Eleni);
        HttpResponseMessage response = await eleni.GetAsync($"{Changes}?organizationId={patras}");
        Assert.Equal("/account/access-denied", response.RequestMessage!.RequestUri!.AbsolutePath);
    }

    // Names, and an admin's words about people: never kept by a browser or proxy, on either history page, nor on "not found".
    [Fact]
    public async Task BothHistoryPages_AreNeverCached()
    {
        HttpClient eleni = await SignedInAsync(Eleni);
        foreach (string url in new[] { Changes, $"{Changes}?q=Giorgos", $"/admin/{Athens}/members/{UserId(Giorgos)}/history" })
        {
            HttpResponseMessage response = await eleni.GetAsync(url);
            // Set by the page itself, as My schedule does: not left to the antiforgery token's "no-cache, no-store", which
            // only comes with a form on the page.
            Assert.True(response.Headers.CacheControl?.ToString() == "no-store", $"{url}: {response.Headers.CacheControl}");
        }
        // "Not found" (the error page re-executed after it) still isn't kept.
        HttpResponseMessage notFound = await eleni.GetAsync($"/admin/{Athens}/members/{Guid.NewGuid()}/history");
        Assert.True(notFound.Headers.CacheControl?.NoStore == true);
    }

    [Fact]
    public async Task Members_AndEachHistory_LinkToIt()
    {
        HttpClient eleni = await SignedInAsync(Eleni);
        string href = $"href=\"admin/{Athens}/members/changes\"";
        Assert.Contains(href, await eleni.GetStringAsync($"/admin/{Athens}/members"));
        Assert.Contains(href, await eleni.GetStringAsync($"/admin/{Athens}/members/{UserId(Giorgos)}/history"));
    }

    [Fact]
    public async Task ThePagerReadsInGreek()
    {
        using IDisposable languages = factory.KeepingLanguages();
        DateTime top = factory.UtcNow.AddYears(5);
        (_, List<int> events) = await PersonWithEventsAsync("Pagina", 55, top);
        try
        {
            HttpClient eleni = factory.CreateBrowser();
            await eleni.SignInReadingAsync(Eleni, Languages.Greek);
            string first = WebUtility.HtmlDecode(await eleni.GetStringAsync(Changes));
            Assert.Contains("Σελίδες αλλαγών", first);
            string second = WebUtility.HtmlDecode(await eleni.GetStringAsync(Link(first, "Παλαιότερες")!));
            Assert.NotNull(Link(second, "Νεότερες"));
        }
        finally
        {
            Forget(events);
        }
    }
}
