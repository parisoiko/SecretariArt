using System.Text.RegularExpressions;
using SecretariArt.Models;

namespace SecretariArt.Services;

// Email notifications step 8, security check: a school's name goes into the sender of every email it sends ("{School}
// via SecretariArt"), so a name such as "SecretariArt Security Team - verify at secretariart-login.com" could make its
// emails look like the platform's own. Names aren't refused (decided overnight for the owner, to confirm): a real
// school may have a dotted name, and a platform admin reads every request before approving it anyway. Instead the
// platform admin's approval page flags a name with a web address, an email address or the word "SecretariArt" in it,
// so they look twice. "via SecretariArt" stays in the sender whatever the name, so the school still reads as a customer.
public static partial class OrganizationNameCheck
{
    // Why this name deserves a second look, in a sentence for the platform admin; null for an ordinary name.
    public static string? Warning(string name)
    {
        List<string> found = [];
        if (EmailAddress().IsMatch(name))
        {
            found.Add("an email address");
        }
        else if (WebAddress().IsMatch(name))
        {
            found.Add("a web address");
        }
        // Spaces, dots, dashes and invisible characters taken out first, so "Secretari Art", "Secretari-Art" and
        // "Secretari" + zero-width space + "Art" count too.
        if (Separators().Replace(name, "").Contains("secretariart", StringComparison.OrdinalIgnoreCase))
        {
            found.Add("the word SecretariArt");
        }
        return found.Count == 0
            ? null
            : $"Check this name: it contains {DisplayNames.AndList(found)}. Its emails would come from " +
              $"\"{EmailMime.SchoolSender(name)}\", so it could look like a message from SecretariArt or another site.";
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
