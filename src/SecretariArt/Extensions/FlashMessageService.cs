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
    public void Refuse(HttpContext http, FieldRefusal refusal) => Set(http, message: null, problem: null, refusal);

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
    private void Set(HttpContext http, string? message, string? problem, FieldRefusal? refusal = null)
    {
        if (http.Items[PendingKey] is not Flash pending)
        {
            http.Items[PendingKey] = pending = new Flash();
        }
        pending.Message = message ?? pending.Message;
        pending.Problem = problem ?? pending.Problem;
        pending.Refusal = refusal ?? pending.Refusal;
        http.Response.Cookies.Append(CookieName, protector.Protect(JsonSerializer.Serialize(pending)), Options(http));
    }

    private static CookieOptions Options(HttpContext http) => new()
    {
        Path = "/", HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Lax, IsEssential = true,
    };

    private sealed class Flash
    {
        public string? Message { get; set; }
        public string? Problem { get; set; }
        public FieldRefusal? Refusal { get; set; }
    }
}

// Form: which form on the page ("availability-12"); Field: the input's name there ("To"); Values: what was typed, by
// input name, so the form comes back as it was sent.
public record FieldRefusal(string Form, string Field, string Message, IReadOnlyDictionary<string, string> Values);
