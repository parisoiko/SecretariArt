using Bunit;
using Microsoft.AspNetCore.Components;
using SecretariArt.Client.Members;

namespace SecretariArt.Tests.Components;

// The People table on Members (step 20, WebAssembly): the role buttons and the search, in memory.
public class PeopleTableTests : WebAssemblyIslandTest
{
    private static readonly List<PersonRow> People =
    [
        new("Eleni Papadopoulou", null, "EP", "eleni@demo.example", "6900000001", ["Admin"], IsMe: true),
        new("Ελένη Δημητρίου", "el", "ΕΔ", "eleni.d@demo.example", null, ["Student"], IsMe: false),
        new("Petros Kostas", null, "PK", "petros@demo.example", "6900000002", ["Teacher"], IsMe: false, RemoveUrl: "admin/1/members/p1/remove"),
        new("Dimitra Ioannou", null, "DI", "dimitra@demo.example", null, ["Teacher", "Student"], IsMe: false),
    ];

    private IRenderedComponent<PeopleTable> Render() => Render<PeopleTable>(p => p.Add(c => c.People, People));

    private static List<string> Names(IRenderedComponent<PeopleTable> cut) =>
        cut.FindAll("tbody .fw-medium").Select(n => n.TextContent).ToList();

    private static string Pressed(IRenderedComponent<PeopleTable> cut) =>
        string.Join(",", cut.FindAll(".segmented button").Select(b => b.GetAttribute("aria-pressed")));

    [Fact]
    public void RoleButtons_SayWhichIsPressed_AndFilterTheRows()
    {
        IRenderedComponent<PeopleTable> cut = Render();
        Assert.Equal("true,false,false,false", Pressed(cut));
        Assert.Equal(4, Names(cut).Count);

        cut.FindAll(".segmented button").Single(b => b.TextContent.Contains("Teachers")).Click();

        Assert.Equal("false,false,true,false", Pressed(cut));
        Assert.Equal(["Petros Kostas", "Dimitra Ioannou"], Names(cut));
    }

    [Fact]
    public void RoleButtons_CountEachRole()
    {
        IRenderedComponent<PeopleTable> cut = Render();

        string[] labels = cut.FindAll(".segmented button").Select(b => string.Join(" ", b.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).ToArray();

        Assert.Equal(["All 4", "Admins 1", "Teachers 2", "Students 2"], labels);
    }

    [Theory]
    [InlineData("ελενη", "Ελένη Δημητρίου")] // no accent, lower case
    [InlineData("ΕΛΕΝΗ", "Ελένη Δημητρίου")] // capitals, as Greek is written without accents
    [InlineData("ELENI P", "Eleni Papadopoulou (you)")]
    [InlineData("6900000002", "Petros Kostas")] // the phone
    [InlineData("dimitra@", "Dimitra Ioannou")] // the email
    public void Search_IgnoresCaseAndAccents(string term, string found)
    {
        IRenderedComponent<PeopleTable> cut = Render();

        cut.Find("input[type=search]").Input(term);

        Assert.Equal([found], Names(cut));
    }

    [Fact]
    public void Search_AndRole_Together()
    {
        IRenderedComponent<PeopleTable> cut = Render();

        cut.Find("input[type=search]").Input("eleni");
        cut.FindAll(".segmented button").Single(b => b.TextContent.Contains("Students")).Click();

        Assert.Equal(["Ελένη Δημητρίου"], Names(cut));
    }

    [Fact]
    public void NoOneMatches_IsSaid()
    {
        IRenderedComponent<PeopleTable> cut = Render();
        Assert.Empty(cut.FindAll("[role=status]"));

        cut.Find("input[type=search]").Input("nobody here");

        Assert.Empty(Names(cut));
        Assert.Equal("No one matches.", cut.Find("[role=status]").TextContent);
    }

    // B6: a row links to the remove page when the server gave it an address (an admin only, as Eleni here, has none).
    [Fact]
    public void ARowWithARemoveAddress_LinksToIt_NamingThePerson()
    {
        IRenderedComponent<PeopleTable> cut = Render();

        var links = cut.FindAll("a.btn-outline-danger");

        Assert.Single(links);
        Assert.Equal("admin/1/members/p1/remove", links[0].GetAttribute("href"));
        Assert.Equal("Remove Petros Kostas…", links[0].TextContent);
    }

    [Fact]
    public void ServerRendered_ShowsEveryone_WithoutFilters()
    {
        // The first paint (and the whole page with JavaScript off): filters that can't work yet aren't shown (22d).
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        IRenderedComponent<PeopleTable> cut = Render();

        Assert.Equal(4, Names(cut).Count);
        Assert.Empty(cut.FindAll(".segmented"));
        Assert.Empty(cut.FindAll("input[type=search]"));
    }
}
