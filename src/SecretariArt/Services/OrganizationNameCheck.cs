using System.Globalization;
using System.Text.RegularExpressions;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// Email notifications step 8, security check: a school's name goes into the sender of every email it sends ("{School}
// via SecretariArt"), so a name such as "SecretariArt Security Team - verify at secretariart-login.com" could make its
// emails look like the platform's own. Names aren't refused (decided overnight for the owner, to confirm): a real
// school may have a dotted name, and a platform admin reads every request before approving it anyway. Instead the
// platform admin's approval page flags a name with a web address, an email address or the word "SecretariArt" in it,
// so they look twice. "via SecretariArt" stays in the sender whatever the name, so the school still reads as a customer.
public static partial class OrganizationNameCheck
{
    // Why this name deserves a second look, in a sentence for the platform admin, in the culture given (their page's;
    // English without one, Greek step 5); null for an ordinary name. sender: what to put where the emails' sender goes
    // ("{0}", for a page to put the sender there with its own lang; the sender itself by default).
    public static string? Warning(string name, CultureInfo? culture = null, string? sender = null)
    {
        CultureInfo c = culture ?? Languages.EnglishCulture;
        string Word(string key) => ResourceText.Get<AdminText>(key, c);
        List<string> found = [];
        if (EmailAddress().IsMatch(name))
        {
            found.Add(Word("NameCheck.Email"));
        }
        else if (WebAddress().IsMatch(name))
        {
            found.Add(Word("NameCheck.Web"));
        }
        // Spaces, dots, dashes and invisible characters taken out first, so "Secretari Art", "Secretari-Art" and
        // "Secretari" + zero-width space + "Art" count too.
        if (Separators().Replace(name, "").Contains("secretariart", StringComparison.OrdinalIgnoreCase))
        {
            found.Add(Word("NameCheck.Word"));
        }
        // The sender as the emails write it, in the reader's language ("… via SecretariArt", "… μέσω SecretariArt").
        return found.Count == 0
            ? null
            : ResourceText.Format<AdminText>("NameCheck.Warning", c, ResourceText.AndList(found, c), sender ?? EmailMime.SchoolSender(name, c));
    }

    [GeneratedRegex(@"\S+@\S+\.\S+")]
    private static partial Regex EmailAddress();

    // "http://…", "www.…", or a dotted name ending in letters ("secretariart-login.com", "school.gr"): a dot with no
    // space after it, so "St. Mary's" isn't one.
    [GeneratedRegex(@"(?i)https?://|www\.|[\p{L}\p{N}-]\.[\p{L}]{2,}\b")]
    private static partial Regex WebAddress();

    [GeneratedRegex(@"[\s\p{P}\p{S}\p{Cf}]+")]
    private static partial Regex Separators();
}
