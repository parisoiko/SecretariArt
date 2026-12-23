using System.Text;
using SecretariArt.Services;

namespace SecretariArt.Extensions;

public static class CalendarFeedEndpoints
{
    // Calendar milestone, step 2 (docs/plans/2026-12-15-calendar-export.md, default 7): the subscription link, and the
    // two buttons on My schedule that make one (or a new one) and turn it off.
    public const string MakePath = "/schedule/calendar-link";
    public const string TurnOffPath = "/schedule/calendar-link/off";

    public static void MapCalendarFeedEndpoints(this WebApplication app)
    {
        MapFeed(app);
        MapNotTheFeed(app);
        MapButtons(app);
    }

    // The address a calendar app fetches, from Google's or Apple's servers or the phone itself: no cookie, no page, so
    // anonymous and with no antiforgery (it changes nothing). The token is the only authority, as with an email's
    // turn-off link: it names one person, and all it gives is their own classes. A token that isn't anyone's (made up,
    // or a link made new or turned off) gets the site's ordinary 404, the same whichever it is, so nothing tells a link
    // that once worked from one that never did.
    //
    // Built fresh at every fetch (CalendarService.BuildAsync, from live memberships): a school the person has left drops
    // out, a moved class moves. In the owner's saved language, never the fetching client's.
    //
    // Its limits are counted here (CalendarFeedLimits; see there for why not as policies), and the global flood guard
    // leaves it alone (shared calendar-provider addresses).
    private static void MapFeed(WebApplication app) =>
        app.MapMethods($"{CalendarFeedService.PathPrefix}/{{token}}.ics", [HttpMethods.Get, HttpMethods.Head],
                async (string token, HttpContext http, ICalendarFeedService feeds, ICalendarService calendars, CalendarFeedLimits limits) =>
                {
                    // On every answer, the 404 too: no search engine keeps the address, and no link followed from
                    // whatever shows it carries the address on in a Referer header.
                    http.Response.Headers["X-Robots-Tag"] = "noindex";
                    http.Response.Headers["Referrer-Policy"] = "no-referrer";

                    IResult tooMany = Results.StatusCode(StatusCodes.Status429TooManyRequests);
                    // Not even shaped like a token: no look-up, counted with the unknown ones.
                    if (!CalendarFeedService.LooksLikeToken(token))
                    {
                        return limits.CountUnknown(http) ? Results.NotFound() : tooMany;
                    }
                    // An address that has used up its tries at unknown tokens costs no database look-up until its
                    // window frees up.
                    if (!limits.AddressHasRoom(http))
                    {
                        return tooMany;
                    }
                    string? owner = await feeds.OwnerAsync(token);
                    if (owner == null)
                    {
                        return limits.CountUnknown(http) ? Results.NotFound() : tooMany;
                    }
                    if (!limits.CountLink(http, owner))
                    {
                        return tooMany;
                    }
                    string file = await calendars.BuildAsync(owner, SiteUrl(http.Request));
                    // The calendar app may keep it for 15 minutes; nothing shared (a proxy) may keep it at all.
                    http.Response.Headers.CacheControl = "private, max-age=900";
                    // Shown, not saved, if a browser opens the link; and if it saves it anyway, under the download's
                    // name, never the token (QA C5).
                    http.Response.Headers.ContentDisposition = $"inline; filename=\"{CalendarService.FileName}\"";
                    // UTF-8 without a byte-order mark, as the download (some calendar apps show one as a stray character).
                    return Results.File(new UTF8Encoding(false).GetBytes(file), "text/calendar; charset=utf-8");
                })
            .AllowAnonymous()
            .WithMetadata(new FeedEndpoint());

    // Any other address under /calendar/ (the link with ".ics" cut off by an app, say): the same ordinary 404 as an
    // unknown token, anonymously. Otherwise the fallback policy would send it to sign-in with the whole address, token
    // included, in ReturnUrl (QA C3). Not counted with the unknown tokens: apps that trim ".ics" fetch from shared
    // provider addresses, and would use up that budget and get the address's real feeds refused. No FeedEndpoint mark,
    // so the global flood guard covers it instead. Any method: a POST must not reach sign-in either.
    private static void MapNotTheFeed(WebApplication app) =>
        app.Map($"{CalendarFeedService.PathPrefix}/{{**rest}}", (HttpContext http) =>
                {
                    http.Response.Headers["X-Robots-Tag"] = "noindex";
                    http.Response.Headers["Referrer-Policy"] = "no-referrer";
                    return Results.NotFound();
                })
            .AllowAnonymous();

    // "Make a subscription link" / "Make a new link" and "Turn off": the signed-in person's own link only, so they take
    // nothing from the form but the antiforgery token. Endpoints rather than the page's own forms, so they get a rate
    // limit of their own (CalendarLink, per person) without it covering My schedule's check-ins.
    private static void MapButtons(WebApplication app)
    {
        app.MapPost(MakePath, async (HttpContext http, ICalendarFeedService feeds, FlashMessageService flash) =>
                {
                    flash.Report(http, await feeds.MakeAsync(http.User.UserId()));
                    return Results.LocalRedirect(BackToCard);
                })
            .RequireAuthorization()
            .RequireAntiforgeryToken()
            .RequireRateLimiting(RateLimitPolicies.CalendarLink);

        app.MapPost(TurnOffPath, async (HttpContext http, ICalendarFeedService feeds, FlashMessageService flash) =>
                {
                    flash.Report(http, await feeds.TurnOffAsync(http.User.UserId()));
                    return Results.LocalRedirect(BackToCard);
                })
            .RequireAuthorization()
            .RequireAntiforgeryToken()
            .RequireRateLimiting(RateLimitPolicies.CalendarLink);
    }

    // Marks the feed endpoint itself, which the global flood guard leaves alone (RateLimitPolicies): by endpoint, not by
    // path, so any other address under /calendar/ (or another method on the feed's) is still guarded.
    public sealed class FeedEndpoint;

    // My schedule's week, at the card.
    private const string BackToCard = "/schedule#calendar-title";

    // The request's own address, for links when Email:PublicUrl isn't set (Development only: it's required everywhere
    // else, so outside Development the Host header never shapes a link).
    public static string SiteUrl(HttpRequest request) => $"{request.Scheme}://{request.Host}{request.PathBase}/";
}
