using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// Calendar milestone, step 2: the subscription link's token (CalendarFeedService). One link per person; a new link
// replaces the token and turning off deletes it, and either way the old token is no one's at once.
public sealed class CalendarFeedServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly string _giorgos, _dimitra, _eleni;
    private readonly int _athens;

    public CalendarFeedServiceTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
        _giorgos = AddUser("giorgos");
        _dimitra = AddUser("dimitra");
        _eleni = AddUser("eleni");
        var athens = new Organization
        {
            Name = "Athens Drama School", City = "Athens", ContactEmail = "office@test.example", Status = OrganizationStatus.Active,
            InviteCode = "ATHENS26", RequestedById = _eleni,
        };
        _db.Organizations.Add(athens);
        _db.SaveChanges();
        _athens = athens.Id;
        // A link is for someone who teaches or studies somewhere: Giorgos studies, Dimitra teaches, Eleni only runs it.
        Member(_giorgos, MembershipRole.Student);
        Member(_dimitra, MembershipRole.Teacher);
        Member(_eleni, MembershipRole.Admin);
    }

    private Membership Member(string userId, MembershipRole role)
    {
        var membership = new Membership { UserId = userId, OrganizationId = _athens, Role = role, Status = MembershipStatus.Active };
        _db.Memberships.Add(membership);
        _db.SaveChanges();
        return membership;
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private string AddUser(string name)
    {
        var user = new ApplicationUser { UserName = $"{name}@test.example", Email = $"{name}@test.example", FirstName = name, LastName = "Test" };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user.Id;
    }

    private CalendarFeedService Service(string? publicUrl = TestEmail.PublicUrl) =>
        new(_db, _clock, TestEmail.Settings(publicUrl), TestText.Schedule);

    [Fact]
    public async Task MakingALink_GivesA43CharacterUrlSafeToken_ThatFindsItsOwner()
    {
        CalendarFeedService feeds = Service();
        Assert.Null(await feeds.TokenAsync(_giorgos));

        ServiceResult made = await feeds.MakeAsync(_giorgos);

        Assert.True(made.Succeeded);
        Assert.Equal("Your calendar link is ready: add it to your calendar app.", made.Message);
        string token = (await feeds.TokenAsync(_giorgos))!;
        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
        Assert.Equal(_giorgos, await feeds.OwnerAsync(token));
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, _db.CalendarFeeds.AsNoTracking().Single().CreatedAt);
        // Everyone's is their own.
        await feeds.MakeAsync(_dimitra);
        Assert.NotEqual(token, await feeds.TokenAsync(_dimitra));
        Assert.Equal(_dimitra, await feeds.OwnerAsync(await feeds.TokenAsync(_dimitra)));
    }

    [Fact]
    public async Task ANewLink_ReplacesTheToken_AndTheOldOneIsNoOnes()
    {
        CalendarFeedService feeds = Service();
        await feeds.MakeAsync(_giorgos);
        string old = (await feeds.TokenAsync(_giorgos))!;

        ServiceResult renewed = await feeds.MakeAsync(_giorgos);

        Assert.Equal("Here's your new calendar link. The old one no longer works.", renewed.Message);
        string fresh = (await feeds.TokenAsync(_giorgos))!;
        Assert.NotEqual(old, fresh);
        Assert.Null(await feeds.OwnerAsync(old));
        Assert.Equal(_giorgos, await feeds.OwnerAsync(fresh));
        Assert.Equal(1, _db.CalendarFeeds.Count());
    }

    [Fact]
    public async Task TurningOff_DeletesTheLink_AndTwiceIsTheSame()
    {
        CalendarFeedService feeds = Service();
        await feeds.MakeAsync(_giorgos);
        string token = (await feeds.TokenAsync(_giorgos))!;

        ServiceResult off = await feeds.TurnOffAsync(_giorgos);

        Assert.Equal("Your calendar link is turned off and no longer works.", off.Message);
        Assert.Null(await feeds.TokenAsync(_giorgos));
        Assert.Null(await feeds.OwnerAsync(token));
        Assert.Empty(_db.CalendarFeeds);
        Assert.True((await feeds.TurnOffAsync(_giorgos)).Succeeded);
    }

    // Only something shaped like a token is looked up, and only the exact token finds its owner: a base64url token's
    // case is part of it. SQL Server's column compares byte by byte (Latin1_General_BIN2), and the service compares the
    // token it found in full besides. Here the column ignores case, as SQL Server's default collation would, so this
    // fails without the service's own comparison.
    [Fact]
    public async Task OnlyTheExactToken_FindsItsOwner_EvenWhereTheColumnIgnoresCase()
    {
        _db.Database.ExecuteSqlRaw("""
            DROP TABLE CalendarFeeds;
            CREATE TABLE CalendarFeeds (UserId TEXT NOT NULL PRIMARY KEY, Token TEXT NOT NULL COLLATE NOCASE, CreatedAt TEXT NOT NULL);
            CREATE UNIQUE INDEX IX_CalendarFeeds_Token ON CalendarFeeds (Token);
            """);
        CalendarFeedService feeds = Service();
        await feeds.MakeAsync(_giorgos);
        string token = (await feeds.TokenAsync(_giorgos))!;
        string otherCase = new(token.Select(c => char.IsUpper(c) ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c)).ToArray());

        Assert.Null(await feeds.OwnerAsync(otherCase));
        Assert.Null(await feeds.OwnerAsync(token[..42]));
        Assert.Null(await feeds.OwnerAsync(token + "A"));
        Assert.Null(await feeds.OwnerAsync(null));
        Assert.Null(await feeds.OwnerAsync(""));
        Assert.Null(await feeds.OwnerAsync(token[..42] + "."));
        Assert.Equal(_giorgos, await feeds.OwnerAsync(token));
    }

    // Two tabs making a first link at the same moment: both find none, one inserts first, and the other's insert fails
    // on the key. That one replaces the row instead, so the last press wins, as it would a second later.
    [Fact]
    public async Task TwoFirstPressesAtOnce_LeaveOneLink_TheLastOne()
    {
        string firstToken = CalendarFeedService.NewToken();
        var inBetween = new InsertFirst(_connection, _giorgos, firstToken);
        await using var other = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>()
            .UseSqlite(_connection).AddInterceptors(inBetween).Options);
        var second = new CalendarFeedService(other, _clock, TestEmail.Settings(), TestText.Schedule);

        ServiceResult made = await second.MakeAsync(_giorgos);

        Assert.True(inBetween.Inserted);
        Assert.True(made.Succeeded);
        Assert.Equal(1, _db.CalendarFeeds.AsNoTracking().Count());
        string token = (await Service().TokenAsync(_giorgos))!;
        Assert.NotEqual(firstToken, token);
        Assert.Null(await Service().OwnerAsync(firstToken));
    }

    // And that other tab then turned its link off before this one could replace it: nothing to replace, so no claim of
    // a link that isn't there.
    [Fact]
    public async Task APressThatFindsTheLinkGoneInBetween_SaysSo()
    {
        var inBetween = new InsertFirst(_connection, _giorgos, CalendarFeedService.NewToken());
        await using var other = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>()
            .UseSqlite(_connection).AddInterceptors(inBetween, new TurnOffBeforeUpdate(_connection)).Options);

        ServiceResult made = await new CalendarFeedService(other, _clock, TestEmail.Settings(), TestText.Schedule).MakeAsync(_giorgos);

        Assert.False(made.Succeeded);
        Assert.Equal("Your calendar link changed in another window at the same moment. Please try again.", made.Error);
        Assert.Empty(_db.CalendarFeeds.AsNoTracking());
    }

    // A failure that isn't another tab's link (here, the account deleted while its link was being made) isn't hidden.
    [Fact]
    public async Task AnyOtherFailure_IsNotSwallowed()
    {
        await using var other = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>()
            .UseSqlite(_connection).AddInterceptors(new DeleteAccountFirst(_connection, _giorgos)).Options);

        await Assert.ThrowsAsync<DbUpdateException>(() => new CalendarFeedService(other, _clock, TestEmail.Settings(), TestText.Schedule).MakeAsync(_giorgos));
    }

    // Only someone who teaches or studies somewhere gets a link: not an admin only, nor someone whose last class role
    // went (a tab left open after a removal must not make a link behind it).
    [Fact]
    public async Task NoOneWithoutALiveClassRole_GetsALink()
    {
        CalendarFeedService feeds = Service();
        ServiceResult adminOnly = await feeds.MakeAsync(_eleni);

        Assert.False(adminOnly.Succeeded);
        Assert.Equal("You don't teach or study at any school now, so there are no classes to put in a calendar.", adminOnly.Error);

        _db.Memberships.Where(m => m.UserId == _giorgos).ExecuteUpdate(set => set.SetProperty(m => m.Status, MembershipStatus.Removed));
        Assert.False((await feeds.MakeAsync(_giorgos)).Succeeded);

        // A school that isn't live (still waiting for approval) doesn't count either.
        _db.Organizations.Where(o => o.Id == _athens).ExecuteUpdate(set => set.SetProperty(o => o.Status, OrganizationStatus.Pending));
        Assert.False((await feeds.MakeAsync(_dimitra)).Succeeded);
        Assert.Empty(_db.CalendarFeeds.AsNoTracking());
    }

    // The account goes just before this save (foreign keys are on in SQLite, as in SQL Server).
    private sealed class DeleteAccountFirst(SqliteConnection connection, string userId) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Memberships WHERE UserId = $user; DELETE FROM AspNetUsers WHERE Id = $user";
            command.Parameters.AddWithValue("$user", userId);
            command.ExecuteNonQuery();
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    // The other tab turning its link off just before each replace this one tries.
    private sealed class TurnOffBeforeUpdate(SqliteConnection connection) : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("UPDATE \"CalendarFeeds\"", StringComparison.Ordinal))
            {
                using SqliteCommand delete = connection.CreateCommand();
                delete.CommandText = "DELETE FROM CalendarFeeds";
                delete.ExecuteNonQuery();
            }
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    // The other tab's insert, just before this one saves.
    private sealed class InsertFirst(SqliteConnection connection, string userId, string token) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public bool Inserted { get; private set; }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!Inserted)
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "INSERT INTO CalendarFeeds (UserId, Token, CreatedAt) VALUES ($user, $token, '2026-01-01 00:00:00')";
                command.Parameters.AddWithValue("$user", userId);
                command.Parameters.AddWithValue("$token", token);
                command.ExecuteNonQuery();
                Inserted = true;
            }
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    [Fact]
    public void TheAddress_ComesFromPublicUrl_NotTheRequest_WhenThereIsOne()
    {
        string token = CalendarFeedService.NewToken();

        Assert.Equal($"{TestEmail.PublicUrl.TrimEnd('/')}/calendar/{token}.ics", Service().Address(token, "http://evil.example/"));
        // Development, with no public address: the request's own.
        Assert.Equal($"http://localhost:5100/calendar/{token}.ics", Service(publicUrl: null).Address(token, "http://localhost:5100/"));
    }

    [Theory]
    [InlineData("https://school.example/calendar/x.ics", "webcal://school.example/calendar/x.ics")]
    [InlineData("http://localhost:5100/calendar/x.ics", "webcal://localhost:5100/calendar/x.ics")]
    public void OpenInCalendarApp_IsTheSameAddress_AsWebcal(string address, string webcal) =>
        Assert.Equal(webcal, CalendarFeedService.Webcal(address));

    [Fact]
    public void Tokens_AreRandom_AndShapedAsTheEndpointExpects()
    {
        var tokens = Enumerable.Range(0, 50).Select(_ => CalendarFeedService.NewToken()).ToList();

        Assert.Equal(50, tokens.Distinct().Count());
        Assert.All(tokens, t => Assert.True(CalendarFeedService.LooksLikeToken(t)));
    }
}
