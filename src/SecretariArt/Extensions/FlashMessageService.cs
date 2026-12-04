using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using SecretariArt.Services;

namespace SecretariArt.Extensions;

// One-off messages that survive a redirect ("Your password has been changed."), shown once by <FlashMessages />
// (Components/Shared/FlashMessages.razor) on the next page.
//
// Until step 17 they were kept in MVC's TempData. Without MVC there is no TempData, so this does what TempData's cookie
// provider did, in a few lines: the message goes into a short-lived cookie, encrypted and signed with ASP.NET Core's
// data protection (as the sign-in cookie is), and the next page reads it and deletes it. Signed, so nobody can make
// the site show words of their choosing; encrypted, so a message naming a student isn't readable in the cookie jar.
public class FlashMessageService(IDataProtectionProvider protection)
{
    private const string CookieName = ".SecretariArt.Flash";
    private static readonly object PendingKey = new();
    private static readonly object TakenKey = new();
    private readonly IDataProtector protector = protection.CreateProtector("SecretariArt.FlashMessages");

    public void Success(HttpContext http, string text) => Set(http, message: text, problem: null);

    public void Problem(HttpContext http, string text) => Set(http, message: null, problem: text);

    // "Message" confirms something that happened; "Problem" explains why nothing did.
    public void Report(HttpContext http, ServiceResult result, string? success = null)
    {
        if (result.Succeeded)
        {
            Success(http, result.Message ?? success ?? "");
        }
        else
        {
            Problem(http, result.Error ?? "");
        }
    }

    // A refusal that belongs to one field of a form posted to an endpoint, which redirects back to the page (a teacher's
    // availability, milestone 8): the page shows it under that field, with what was typed, rather than <FlashMessages />
    // at the top.
    // Cut to size first: a browser drops a cookie over 4 KB, and the refusal (with the page's form) would vanish.
    public void Refuse(HttpContext http, FieldRefusal refusal) => Set(http, message: null, problem: null, refusal with
    {
        Message = FieldRefusals.Cut(refusal.Message, MaxRefusalMessageLength),
        Values = refusal.Values.ToDictionary(v => v.Key, v => FieldRefusals.Cut(v.Value, MaxTypedLength)),
        Others = refusal.Others?.ToDictionary(o => o.Key, o => FieldRefusals.Cut(o.Value, MaxRefusalMessageLength)),
    });

    // A refusal's message and each typed value at most, in characters. With JSON that keeps Greek as it is (2 bytes a
    // letter in UTF-8, not 6 as \uXXXX), a refusal of four fields stays well under 4 KB once encrypted and encoded.
    public const int MaxRefusalMessageLength = 300, MaxTypedLength = 200;

    // The cookie's JSON is encrypted and never written into HTML, so it needn't escape non-ASCII or HTML characters;
    // escaping them would make each Greek letter six bytes.
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // The outcome of a form posted to an endpoint (a charge's Record payment, Change, Waive): a refusal naming one of
    // its fields goes back under that field of that form (formId), with what was typed; anything else is a flash
    // message at the top, as before.
    public void Report(HttpContext http, ServiceResult result, string formId, IReadOnlyDictionary<string, string> typed)
    {
        if (!result.Succeeded && result.Field != null)
        {
            Refuse(http, new FieldRefusal(formId, result.Field, result.Error ?? "", typed));
        }
        else
        {
            Report(http, result);
        }
    }

    // Reads and removes the messages left for this request.
    public (string? Message, string? Problem) Take(HttpContext http)
    {
        Flash? flash = Read(http);
        return (flash?.Message, flash?.Problem);
    }

    // The field refusal left for this request, if any; the layout's Take and the page can both ask, in either order.
    public FieldRefusal? TakeRefusal(HttpContext http) => Read(http)?.Refusal;

    private Flash? Read(HttpContext http)
    {
        if (http.Items.TryGetValue(TakenKey, out object? taken))
        {
            return (Flash?)taken;
        }
        Flash? flash = null;
        if (http.Request.Cookies.TryGetValue(CookieName, out string? cookie))
        {
            http.Response.Cookies.Delete(CookieName, Options(http));
            try
            {
                flash = JsonSerializer.Deserialize<Flash>(protector.Unprotect(cookie));
            }
            catch (Exception e) when (e is CryptographicException or JsonException)
            {
                // Tampered with, or from before the keys changed: show nothing rather than fail the page.
            }
        }
        http.Items[TakenKey] = flash;
        return flash;
    }

    // Both kinds can be set in one request; the cookie is written again with everything so far.
    private void Set(HttpContext http, string? message, string? problem, FieldRefusal? refusal = null, List<FlashLink>? links = null)
    {
        if (http.Items[PendingKey] is not Flash pending)
        {
            http.Items[PendingKey] = pending = new Flash();
        }
        pending.Message = message ?? pending.Message;
        pending.Problem = problem ?? pending.Problem;
        pending.Refusal = refusal ?? pending.Refusal;
        if (links != null)
        {
            pending.Links = links;
            pending.MoreLinks = 0;
        }
        // Links go from the end, counted, until the whole fits (the rest is already cut to size).
        string json = JsonSerializer.Serialize(pending, Json);
        while (pending.Links is { Count: > 0 } kept && System.Text.Encoding.UTF8.GetByteCount(json) > MaxJsonBytes)
        {
            kept.RemoveAt(kept.Count - 1);
            pending.MoreLinks++;
            json = JsonSerializer.Serialize(pending, Json);
        }
        http.Response.Cookies.Append(CookieName, protector.Protect(json), Options(http));
    }

    private static CookieOptions Options(HttpContext http) => new()
    {
        Path = "/", HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Lax, IsEssential = true,
    };

    // A success message with links to what to do next (after removing someone: their payments, the courses whose groups
    // need a teacher). Only addresses on this site are kept. A browser drops a cookie over 4 KB, and the message with
    // it, so the message and each link's text are cut to size, and links that don't fit the budget below are left out
    // and counted instead ("and 3 more").
    public void Success(HttpContext http, string text, IEnumerable<FlashLink> links) =>
        Set(http, message: FieldRefusals.Cut(text, MaxRefusalMessageLength), problem: null, links: links
            .Where(l => LocalUrls.IsLocal(l.Url) && l.Url.Length <= MaxLinkUrlLength)
            .Select(l => l with { Text = FieldRefusals.Cut(l.Text, MaxLinkTextLength) }).ToList());

    // A link's text at most, in characters, and its address (ours are short: "/admin/1/payments/students/{guid}").
    public const int MaxLinkTextLength = 80, MaxLinkUrlLength = 120;

    // The cookie's JSON at most, in UTF-8 bytes. Data protection adds about 100 bytes (key id, IV, signature, padding)
    // and Base64url a third more: 2,400 bytes of JSON make a cookie of about 3.3 KB, under a browser's 4 KB with its
    // name and attributes.
    public const int MaxJsonBytes = 2400;

    // The links left with this request's message (none when there are none), and how many didn't fit.
    public IReadOnlyList<FlashLink> TakeLinks(HttpContext http) => Read(http)?.Links ?? [];

    public int TakeMoreLinks(HttpContext http) => Read(http)?.MoreLinks ?? 0;

    private sealed class Flash
    {
        public string? Message { get; set; }
        public string? Problem { get; set; }
        public FieldRefusal? Refusal { get; set; }
        public List<FlashLink>? Links { get; set; }
        public int MoreLinks { get; set; }
    }
}

// A link shown under a flash message: its text and a site-relative address ("/admin/1/courses/4").
public record FlashLink(string Text, string Url);

// Form: which form on the page ("availability-12"); Field: the input's name there ("To"); Values: what was typed, by
// input name, so the form comes back as it was sent. Others: more fields' messages, by input name, when one post was
// wrong in several places (a teacher's availability with no day and no times): every one shows at once, Field first.
public record FieldRefusal(string Form, string Field, string Message, IReadOnlyDictionary<string, string> Values)
{
    public IReadOnlyDictionary<string, string>? Others { get; init; }
}

// What a form makes of the refusal left for the page (null when there's none, or it's another form's).
public static class FieldRefusals
{
    // The text, at most this many characters (UTF-16 units), never ending on half of a character written as two (an
    // emoji, say), which would no longer be valid text.
    public static string Cut(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }
        if (maxLength <= 0)
        {
            return "";
        }
        return text[..(char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength)];
    }

    // The refusal if it's this form's.
    public static FieldRefusal? For(this FieldRefusal? refusal, string form) => refusal?.Form == form ? refusal : null;

    // The field's message, or null.
    public static string? MessageFor(this FieldRefusal? refusal, string field) =>
        refusal?.Field == field ? refusal.Message : refusal?.Others?.GetValueOrDefault(field);

    // aria-invalid: "true" for each refused field, null (no attribute) for the others.
    public static string? Invalid(this FieldRefusal? refusal, string field) => refusal.MessageFor(field) != null ? "true" : null;

    // What was typed in the field, or what the form shows when there was no refusal.
    public static string? Typed(this FieldRefusal? refusal, string field, string? otherwise) =>
        refusal != null && refusal.Values.TryGetValue(field, out string? typed) ? typed : otherwise;
}
