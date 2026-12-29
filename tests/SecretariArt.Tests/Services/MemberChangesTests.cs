using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// Membership history, step 5: Member changes, read a page at a time (MembershipHistoryService.GetChangesAsync). Newest
// first by At then Id, so events at the same moment keep one order across pages and an event recorded between two pages
// neither repeats nor skips a row; searched by the person's name only; one school's rows only, whatever the cursor.
public sealed class MemberChangesTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MembershipHistoryService _history;
    private readonly ApplicationUser _eleni, _maria, _petros, _nikos, _dimitra;
    private readonly Organization _athens, _patras;
    private readonly DateTime _start = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    public MemberChangesTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
        _history = new MembershipHistoryService(_db);

        _eleni = AddUser("Eleni", "Papadopoulou");
        _maria = AddUser("Maria", "Georgiou");
        _petros = AddUser("Πέτρος", "Αντωνίου");
        _nikos = AddUser("Nikos", "Eleniou");
        _dimitra = AddUser("Δήμητρα", "Χατούπη");
        _athens = AddOrganization("Athens Drama School", "ATHENS26");
        _patras = AddOrganization("Patras Dance Studio", "PATRAS26");
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private ApplicationUser AddUser(string first, string last)
    {
        string email = $"{Guid.NewGuid():N}@test.example";
        var user = new ApplicationUser { EmailConfirmed = true, UserName = email, Email = email, FirstName = first, LastName = last };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private Organization AddOrganization(string name, string code)
    {
        var organization = new Organization { Name = name, City = "Athens", ContactEmail = "office@test.example", Status = OrganizationStatus.Active, InviteCode = code, RequestedById = _eleni.Id };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        return organization;
    }

    // count events for this person at this school, at the given times (one each), decided by `by`.
    private List<int> AddEvents(ApplicationUser user, Organization organization, IEnumerable<DateTime> times,
        ApplicationUser? by = null, string? reason = null)
    {
        Membership membership = _db.Memberships.SingleOrDefault(m => m.UserId == user.Id && m.OrganizationId == organization.Id)
            ?? _db.Memberships.Add(new Membership { UserId = user.Id, OrganizationId = organization.Id, Role = MembershipRole.Student, Status = MembershipStatus.Active }).Entity;
        _db.SaveChanges();
        var events = times.Select(at => new MembershipEvent
        {
            OrganizationId = organization.Id, MembershipId = membership.Id, UserId = user.Id, Role = MembershipRole.Student,
            Kind = reason == null ? MembershipEventKind.Approved : MembershipEventKind.TurnedDown, At = at, ById = by?.Id, Reason = reason,
        }).ToList();
        _db.MembershipEvents.AddRange(events);
        _db.SaveChanges();
        return events.Select(e => e.Id).ToList();
    }

    private IEnumerable<DateTime> Minutes(int count, int from = 0) => Enumerable.Range(from, count).Select(i => _start.AddMinutes(i));

    private static List<int> Ids(SchoolChangesPage page) => page.Changes.Select(c => c.Event.Id).ToList();

    // Every page from the top, following Older.
    private async Task<List<SchoolChangesPage>> AllPagesAsync(Organization organization, string? search = null)
    {
        var pages = new List<SchoolChangesPage> { await _history.GetChangesAsync(organization.Id, search, null) };
        while (pages[^1].Older is ChangesCursor older)
        {
            pages.Add(await _history.GetChangesAsync(organization.Id, search, older));
        }
        return pages;
    }

    [Fact]
    public async Task Pages_OfFifty_NewestFirst_ByTimeThenId_EvenAtTheSameMoment()
    {
        // 60 at one moment (the backfill or one removal of several roles can share one), 60 at others.
        AddEvents(_maria, _athens, Enumerable.Repeat(_start.AddHours(1), 60));
        AddEvents(_petros, _athens, Minutes(60));
        List<int> expected = _db.MembershipEvents.Where(e => e.OrganizationId == _athens.Id)
            .AsEnumerable().OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Select(e => e.Id).ToList();

        List<SchoolChangesPage> pages = await AllPagesAsync(_athens);

        Assert.Equal([50, 50, 20], pages.Select(p => p.Changes.Count));
        Assert.Equal(expected, pages.SelectMany(Ids));
        Assert.Null(pages[0].Newer);
        Assert.NotNull(pages[1].Newer);
        Assert.Null(pages[2].Older);
        // Names only: the person's, as their account is named now.
        Assert.Equal("Maria Georgiou", pages[0].Changes[0].FullName);
    }

    [Fact]
    public async Task AnEventRecordedBetweenPages_NeitherRepeats_NorSkipsARow()
    {
        AddEvents(_maria, _athens, Minutes(70));
        SchoolChangesPage first = await _history.GetChangesAsync(_athens.Id, null, null);

        // Someone acts while the admin reads the first page.
        int newest = AddEvents(_petros, _athens, [_start.AddDays(1)]).Single();
        SchoolChangesPage second = await _history.GetChangesAsync(_athens.Id, null, first.Older);

        Assert.Equal(70, Ids(first).Concat(Ids(second)).Distinct().Count());
        Assert.Equal(Ids(first)[^1] - 1, Ids(second)[0]);
        Assert.Null(second.Older);

        // Newer from the second page: the first page as it was read, with the new event still above it.
        SchoolChangesPage back = await _history.GetChangesAsync(_athens.Id, null, second.Newer);
        Assert.Equal(Ids(first), Ids(back));
        Assert.NotNull(back.Newer);
        Assert.Equal(newest, Ids(await _history.GetChangesAsync(_athens.Id, null, back.Newer))[0]);
    }

    [Fact]
    public async Task NewerThanAlmostTheTop_StartsAgainAtTheTop()
    {
        AddEvents(_maria, _athens, Minutes(60));
        SchoolChangesPage top = await _history.GetChangesAsync(_athens.Id, null, null);
        // Five below the newest: only four newer, fewer than a page, so the top page as a whole.
        MembershipHistoryEntry fifth = top.Changes[4].Event;

        SchoolChangesPage page = await _history.GetChangesAsync(_athens.Id, null, new ChangesCursor(fifth.At, fifth.Id, Older: false));

        Assert.Equal(Ids(top), Ids(page));
        Assert.Null(page.Newer);
    }

    [Fact]
    public async Task TheSearch_MatchesTheFirstOrLastName_InGreekToo_NeverWhoDecided_NorTheReason()
    {
        AddEvents(_maria, _athens, Minutes(3), by: _eleni);
        AddEvents(_petros, _athens, Minutes(2, from: 10), by: _eleni, reason: "Maria asked us to wait");
        AddEvents(_eleni, _athens, Minutes(1, from: 20));

        async Task<List<string>> Names(string search) =>
            (await _history.GetChangesAsync(_athens.Id, search, null)).Changes.Select(c => c.FullName).Distinct().ToList();

        Assert.Equal(["Maria Georgiou"], await Names("Maria"));
        Assert.Equal(["Maria Georgiou"], await Names("Georgiou"));
        Assert.Equal(["Maria Georgiou"], await Names("ria Geo"));
        // Spaces typed twice, or a tab, are one space: first and last name are matched with one between them.
        Assert.Equal(["Maria Georgiou"], await Names("Maria  Georgiou"));
        Assert.Equal(["Maria Georgiou"], await Names("Maria \t Geo"));
        Assert.Equal(["Πέτρος Αντωνίου"], await Names("Αντων"));
        Assert.Equal(["Πέτρος Αντωνίου"], await Names("  Πέτρος  "));
        // Eleni decided Maria's and Petros's: a search for her finds only what happened to her.
        Assert.Equal(["Eleni Papadopoulou"], await Names("Eleni"));
        Assert.Empty(await Names("wait"));
        // Blind to case and accents, as the Members and Books searches are.
        AddEvents(_dimitra, _athens, Minutes(1, from: 30));
        Assert.Equal(["Δήμητρα Χατούπη"], await Names("Δημητρα"));
        Assert.Equal(["Δήμητρα Χατούπη"], await Names("ΔΗΜΗΤΡΑ χατουπη"));
        Assert.Equal(["Πέτρος Αντωνίου"], await Names("πετροσ"));
        Assert.Equal(["Eleni Papadopoulou"], await Names("ELENI"));
        Assert.Equal(["Maria Georgiou"], await Names("maria"));
        // Nothing to search for: everything.
        Assert.Equal(7, (await _history.GetChangesAsync(_athens.Id, "   ", null)).Changes.Count);
    }

    [Fact]
    public async Task TheSearch_MatchesWordByWord_InAnyOrder()
    {
        ApplicationUser thomas = AddUser("Θωμάς", "Ζαΐμης");
        AddEvents(thomas, _athens, Minutes(1));
        AddEvents(_maria, _athens, Minutes(1, from: 10));
        AddEvents(_petros, _athens, Minutes(1, from: 20));
        AddEvents(_nikos, _athens, Minutes(1, from: 30));

        async Task<List<string>> Names(string search) =>
            (await _history.GetChangesAsync(_athens.Id, search, null)).Changes.Select(c => c.FullName).Distinct().ToList();

        // Offices often write the surname first.
        Assert.Equal(["Θωμάς Ζαΐμης"], await Names("Θωμάς Ζαΐμης"));
        Assert.Equal(["Θωμάς Ζαΐμης"], await Names("Ζαΐμης Θωμάς"));
        Assert.Equal(["Θωμάς Ζαΐμης"], await Names("ζαιμησ θωμα"));
        Assert.Equal(["Maria Georgiou"], await Names("geo maria"));
        Assert.Equal(["Maria Georgiou"], await Names("Georgiou  Maria"));
        // Every word must be in the same person's names: one word each from two people finds nobody.
        Assert.Empty(await Names("Maria Αντωνίου"));
        Assert.Empty(await Names("Maria Papadopoulou"));
        // A word is never matched across the gap between first and last name.
        Assert.Empty(await Names("iageo"));
    }

    [Fact]
    public async Task TheSearch_CarriesAcrossPages()
    {
        AddEvents(_maria, _athens, Minutes(55));
        AddEvents(_petros, _athens, Minutes(55, from: 100));

        List<SchoolChangesPage> pages = await AllPagesAsync(_athens, "Maria");

        Assert.Equal([50, 5], pages.Select(p => p.Changes.Count));
        Assert.All(pages.SelectMany(p => p.Changes), c => Assert.Equal("Maria Georgiou", c.FullName));
    }

    [Fact]
    public async Task ASearchMatchingThousandsOfPeople_StillPagesInOrder()
    {
        // More people than SQL Server's 2,100 parameters: the ids travel as one parameter.
        var users = Enumerable.Range(0, 2500).Select(i =>
        {
            string email = $"many{i}@test.example";
            return new ApplicationUser { EmailConfirmed = true, UserName = email, Email = email, FirstName = "Many", LastName = $"Tester{i}" };
        }).ToList();
        _db.Users.AddRange(users);
        _db.SaveChanges();
        var memberships = users.Select(u => new Membership { UserId = u.Id, OrganizationId = _athens.Id, Role = MembershipRole.Student, Status = MembershipStatus.Active }).ToList();
        _db.Memberships.AddRange(memberships);
        _db.SaveChanges();
        _db.MembershipEvents.AddRange(memberships.Select((m, i) => new MembershipEvent
        {
            OrganizationId = _athens.Id, MembershipId = m.Id, UserId = m.UserId, Role = MembershipRole.Student,
            Kind = MembershipEventKind.Approved, At = _start.AddSeconds(i % 100),
        }));
        _db.SaveChanges();
        AddEvents(_maria, _athens, Minutes(5));
        List<int> expected = _db.MembershipEvents.Where(e => e.OrganizationId == _athens.Id && e.User!.FirstName == "Many")
            .AsEnumerable().OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Select(e => e.Id).ToList();

        List<SchoolChangesPage> pages = await AllPagesAsync(_athens, "many");

        Assert.Equal(50, pages.Count);
        Assert.Equal(expected, pages.SelectMany(Ids));
    }

    // On SQL Server the ids are one parameter read with OPENJSON, not one parameter each (the limit is 2,100).
    [Fact]
    public void OnSqlServer_TheMatchedIds_AreOneParameter()
    {
        using var sqlServer = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>()
            .UseSqlServer("Server=(none);Database=none").Options);
        // Under the limit, where a parameter per id would still be possible.
        string[] ids = Enumerable.Range(0, 1500).Select(i => $"id{i}").ToArray();
        string sql = sqlServer.MembershipEvents.Where(e => e.OrganizationId == 1 && EF.Parameter(ids).Contains(e.UserId)).ToQueryString();
        Assert.Contains("OPENJSON", sql);
        Assert.Single(Regex.Matches(sql, "DECLARE"));
    }

    [Fact]
    public async Task OneSchoolsRowsOnly_WhateverTheSearch_OrACursorFromAnotherSchool()
    {
        AddEvents(_maria, _athens, Minutes(3));
        // Maria at Patras too, and Nikos, whose name holds "Eleni".
        AddEvents(_maria, _patras, Minutes(60, from: 5));
        AddEvents(_nikos, _patras, Minutes(1, from: 100));

        List<SchoolChangesPage> athens = await AllPagesAsync(_athens);
        Assert.Single(athens);
        Assert.Equal(3, athens[0].Changes.Count);
        Assert.Empty((await _history.GetChangesAsync(_athens.Id, "Eleniou", null)).Changes);
        Assert.Equal(3, (await _history.GetChangesAsync(_athens.Id, "Maria", null)).Changes.Count);

        // A Patras cursor at Athens: Athens's rows past that point, never Patras's.
        ChangesCursor patrasCursor = (await _history.GetChangesAsync(_patras.Id, null, null)).Older!;
        SchoolChangesPage page = await _history.GetChangesAsync(_athens.Id, null, patrasCursor);
        HashSet<int> athensIds = _db.MembershipEvents.Where(e => e.OrganizationId == _athens.Id).Select(e => e.Id).ToHashSet();
        Assert.All(Ids(page), id => Assert.Contains(id, athensIds));
    }

    [Fact]
    public async Task NoChanges_IsAnEmptyPage_WithNoLinks()
    {
        SchoolChangesPage page = await _history.GetChangesAsync(_athens.Id, null, new ChangesCursor(_start, 5, Older: true));
        Assert.Empty(page.Changes);
        Assert.Null(page.Newer);
        Assert.Null(page.Older);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12")]
    [InlineData("1-2-3")]
    [InlineData("-1-2")]
    [InlineData("1--2")]
    [InlineData("+1-2")]
    [InlineData(" 1-2")]
    [InlineData("1.5-2")]
    [InlineData("1-2147483648")]
    [InlineData("3155378976000000000-1")]
    [InlineData("1-٣")]
    [InlineData("00000000000000000000000000001-1")]
    public void ACursor_IsTwoPlainNumbers_OrNothing(string? value)
    {
        Assert.Null(ChangesCursor.Parse(value, older: true));
    }

    [Fact]
    public void ACursor_ReadsBackWhatItWrote()
    {
        var cursor = new ChangesCursor(new DateTime(2026, 12, 28, 10, 15, 30, DateTimeKind.Utc).AddTicks(1234567), 42, Older: true);
        ChangesCursor? read = ChangesCursor.Parse(cursor.Value, older: true);
        Assert.Equal(cursor, read);
        Assert.Equal(DateTimeKind.Utc, read!.At.Kind);
        Assert.False(ChangesCursor.Parse(cursor.Value, older: false)!.Older);
    }

    [Fact]
    public void ALongSearch_IsCutToTheLongestName()
    {
        Assert.Equal(new string('x', MembershipHistoryService.SearchMaxLength), MembershipHistoryService.Search(new string('x', 5000)));
        Assert.Null(MembershipHistoryService.Search("  "));
        Assert.Equal("Maria", MembershipHistoryService.Search(" Maria "));
        Assert.Equal("Eleni Pap", MembershipHistoryService.Search("Eleni  \n Pap"));
    }
}
