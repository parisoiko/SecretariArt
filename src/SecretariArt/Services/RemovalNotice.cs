using SecretariArt.Models;

namespace SecretariArt.Services;

// What a person removed from an organisation is told (B6 step 4, Q6): one bell notification and one email, built from
// the same facts, naming only that school. No reason: the admin types none.
//   Bell:  "Athens Drama School: you're no longer a teacher there. You no longer teach Acting I (group A)."
//   Email: "You're no longer a teacher at Athens Drama School" with the same sentences in the body (EmailContent:
//          EmailRenderer makes its HTML and plain-text parts).
public record RemovalNotice(string Bell, string? BellUrl, EmailContent Email)
{
    // A teacher's groups are named up to this many; the rest are counted ("and 2 more groups").
    public const int GroupsNamed = 3;

    public const string PaymentsPath = "/payments";

    // what: the roles removed, as the admin's message says them ("student", "teacher and student", "admin, teacher and student"), given its article here ("an admin").
    // groups: the groups they no longer teach. cancelledCheckIns: their upcoming check-ins the removal cancelled.
    // owes: whether they still owe the school money (then they're pointed at My payments).
    // siteUrl: the site's public address for the email's link (none: the email names the page without a link).
    public static RemovalNotice For(
        string school, string firstName, string what, IReadOnlyList<string> groups, int cancelledCheckIns, bool owes, string? siteUrl)
    {
        var details = new List<string>();
        if (groups.Count > 0)
        {
            details.Add($"You no longer teach {GroupList(groups)}.");
        }
        if (cancelledCheckIns > 0)
        {
            details.Add(cancelledCheckIns == 1
                ? "Your upcoming check-in was cancelled: you won't be billed for it."
                : $"Your {DisplayNames.Plural(cancelledCheckIns, "upcoming check-in")} were cancelled: you won't be billed for them.");
        }
        const string owed = "What you still owe there is on My payments";

        // Cut to fit its column before the payments sentence goes on, so a long list of groups can never cut that off.
        string ending = owes ? $" {owed}." : "";
        string bell = DisplayNames.Truncate($"{school}: you're no longer {DisplayNames.WithArticle(what)} there." + string.Concat(details.Select(d => " " + d)),
            TextLimits.Long - ending.Length) + ending;

        string? link = siteUrl is { Length: > 0 } ? $"{siteUrl.TrimEnd('/')}{PaymentsPath}" : null;
        string role = DisplayNames.WithArticle(what);
        string first = $"You're no longer {role} at {school}." + string.Concat(details.Select(d => " " + d));
        var email = new EmailContent
        {
            Subject = $"You're no longer {role} at {school}",
            Greeting = $"Hello {firstName},",
            // Without an address for the site, My payments is named without a link.
            Paragraphs = owes && link == null ? [first, $"{owed}."] : [first],
            Link = owes && link != null ? new EmailLink(owed, "Open My payments", link) : null,
            Why = $"You get this email because you were {role} at {school}.",
            School = school,
            // The school's own email ("Sent by SecretariArt for …"); NotificationService sets the same when it sends it.
            FromSchool = true,
        };

        return new RemovalNotice(bell, owes ? PaymentsPath : null, email);
    }

    // "A", "A and B", "A, B and C", "A, B, C and 2 more groups".
    private static string GroupList(IReadOnlyList<string> groups)
    {
        var named = groups.Take(GroupsNamed).ToList();
        int more = groups.Count - named.Count;
        if (more > 0)
        {
            return $"{string.Join(", ", named)} and {DisplayNames.Plural(more, "more group")}";
        }
        return DisplayNames.AndList(named);
    }
}
