using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// Calendar milestone, step 2 (docs/plans/2026-12-15-calendar-export.md, default 7): the person's subscription link, the
// address a calendar app fetches without signing in, so it follows moved classes by itself. One link per person, for
// all their schools. The token is the only authority, so it's long and random; it is never emailed or put in a
// notification, and never written to a log (RateLimitPolicies cuts it out of the one log line that has the path).
// A password change or reset keeps it (a reset would otherwise empty everyone's phone calendar without a word), and
// so does being removed from a school: the feed is built from live memberships at every fetch, so that school drops out.
public interface ICalendarFeedService
{
    // The person's token, or null when they have no link.
    Task<string?> TokenAsync(string userId);

    // "Make a subscription link", and "Make a new link": a fresh token either way, so an old address stops at once.
    Task<ServiceResult> MakeAsync(string userId);

    // "Turn off": the link goes, and its address answers 404 like one that never existed.
    Task<ServiceResult> TurnOffAsync(string userId);

    // Whose link this is, or null for a token that isn't (or is no longer) anyone's, or isn't a token at all.
    Task<string?> OwnerAsync(string? token);

    // The link's full address. siteUrl: the request's own ("https://host/"), used only when Email:PublicUrl isn't set
    // (Development; it's required everywhere else), so outside Development the Host header never shapes the link.
    string Address(string token, string? siteUrl);
}

public class CalendarFeedService(SecretariArtDbContext db, TimeProvider clock, IOptions<EmailSettings> emailSettings, IStringLocalizer<ScheduleText> T)
    : ICalendarFeedService
{
    // 32 random bytes: 256 bits, nothing to guess. Base64url, 43 characters, safe in a path with no escaping.
    public const int TokenBytes = 32;
    public const int TokenLength = 43;

    public const string PathPrefix = "/calendar";

    public static string FeedPath(string token) => $"{PathPrefix}/{token}.ics";

    public static string NewToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(TokenBytes));

    // Only something shaped like our tokens goes to the database (anything else can't be one).
    public static bool LooksLikeToken(string? token) =>
        token is { Length: TokenLength } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public async Task<string?> TokenAsync(string userId) =>
        await db.CalendarFeeds.AsNoTracking().Where(f => f.UserId == userId).Select(f => f.Token).FirstOrDefaultAsync();

    public async Task<ServiceResult> MakeAsync(string userId)
    {
        // Only for someone who teaches or studies somewhere: a removal that leaves them neither deletes the link
        // (MembershipService.RemoveAsync), and a press from a tab left open must not make a new one behind it.
        if (!await db.Memberships.Live().AnyAsync(m => m.UserId == userId && m.Role != MembershipRole.Admin))
        {
            return ServiceResult.Fail(T["Calendar.Feed.NoClasses"]);
        }
        string token = NewToken();
        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (await ReplaceAsync(userId, token, now))
        {
            return ServiceResult.Ok(T["Calendar.Feed.Renewed"]);
        }
        db.CalendarFeeds.Add(new CalendarFeed { UserId = userId, Token = token, CreatedAt = now });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Another tab made one at the same moment (its row now holds the key): this one replaces it, so the newest
            // press wins, as it would a second later. An account that no longer exists isn't a race, and isn't ours
            // to hide.
            db.ChangeTracker.Clear();
            if (!await db.Users.AnyAsync(u => u.Id == userId))
            {
                throw;
            }
            if (!await ReplaceAsync(userId, token, now))
            {
                // The other tab's link was turned off again in between (or never stayed): nothing to replace, so say
                // so rather than claim a link.
                return ServiceResult.Fail(T["Calendar.Feed.Race"]);
            }
        }
        return ServiceResult.Ok(T["Calendar.Feed.Made"]);
    }

    private async Task<bool> ReplaceAsync(string userId, string token, DateTime now) =>
        await db.CalendarFeeds.Where(f => f.UserId == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(f => f.Token, token).SetProperty(f => f.CreatedAt, now)) > 0;

    public async Task<ServiceResult> TurnOffAsync(string userId)
    {
        // Already off (a second tab, a double press): the same answer, since the link is off either way.
        await db.CalendarFeeds.Where(f => f.UserId == userId).ExecuteDeleteAsync();
        return ServiceResult.Ok(T["Calendar.Feed.TurnedOff"]);
    }

    public async Task<string?> OwnerAsync(string? token)
    {
        if (!LooksLikeToken(token))
        {
            return null;
        }
        // An indexed equality look-up, then the same comparison in full: SQL Server's default collation ignores case,
        // and a base64url token's case is part of it. FixedTimeEquals, so how long the comparison takes says nothing.
        var found = await db.CalendarFeeds.AsNoTracking().Where(f => f.Token == token)
            .Select(f => new { f.UserId, f.Token }).FirstOrDefaultAsync();
        return found != null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(found.Token), Encoding.ASCII.GetBytes(token!))
            ? found.UserId
            : null;
    }

    public string Address(string token, string? siteUrl)
    {
        string site = (emailSettings.Value.PublicUrl is { Length: > 0 } configured ? configured : siteUrl ?? "").TrimEnd('/');
        return site + FeedPath(token);
    }

    // The same address for calendar apps: webcal:// asks the device to subscribe rather than download (not a registered
    // scheme, but Apple Calendar, Outlook and most phones open it). https and http (Development) both become webcal://.
    public static string Webcal(string address) =>
        address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "webcal://" + address["https://".Length..]
        : address.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "webcal://" + address["http://".Length..]
        : address;
}
