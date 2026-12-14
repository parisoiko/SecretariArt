using System.Globalization;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// What a person removed from an organisation is told (B6 step 4, Q6): one bell notification and one email, built from
// the same facts, naming only that school. No reason: the admin types none.
//   Bell:  "Athens Drama School: you're no longer a teacher there. You no longer teach Acting I (group A)." (BellText, in
//          the person's own language: MembershipService words it for them.)
//   Email: "You're no longer a teacher at Athens Drama School" with the same sentences in the body (EmailContent:
//          EmailRenderer makes its HTML and plain-text parts).
public record RemovalNotice(string? BellUrl, EmailContent Email)
{
    // A teacher's groups are named up to this many; the rest are counted ("and 2 more groups").
    public const int GroupsNamed = 3;

    public const string PaymentsPath = "/payments";

    // what: the roles removed, as the admin's message says them ("student", "teacher and student", "admin, teacher and student"), given its article here ("an admin").
    // groups: the groups they no longer teach. cancelledCheckIns: their upcoming check-ins the removal cancelled.
    // owes: whether they still owe the school money (then they're pointed at My payments).
    // siteUrl: the site's public address for the email's link (none: the email names the page without a link).
    // The email, English until Greek step 7. The bell is BellText's, worded for the person's own language.
    public static RemovalNotice For(
        string school, string firstName, string what, IReadOnlyList<string> groups, int cancelledCheckIns, bool owes, string? siteUrl)
    {
        var details = new List<string>();
        if (groups.Count > 0)
        {
            details.Add($"You no longer teach {GroupList(groups, Languages.EnglishCulture)}.");
        }
        if (cancelledCheckIns > 0)
        {
            details.Add(cancelledCheckIns == 1
                ? "Your upcoming check-in was cancelled: you won't be billed for it."
                : $"Your {DisplayNames.Plural(cancelledCheckIns, "upcoming check-in")} were cancelled: you won't be billed for them.");
        }
        const string owed = "What you still owe there is on My payments";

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

        return new RemovalNotice(owes ? PaymentsPath : null, email);
    }

    // The bell, in a language (Greek step 6). role: the roles as a sentence says them in that language ("a teacher and
    // student", «Εκπαιδευτικός» και «Σπουδαστής»; DisplayNames.RolesInSentence with its article); severalRoles: Greek
    // says "τους ρόλους" for more than one. groups: the groups they no longer teach, titled in that language.
    // Cut to fit its column before the payments sentence goes on, so a long list of groups can never cut that off.
    public static string BellText(
        string school, string role, bool severalRoles, IReadOnlyList<string> groups, int cancelledCheckIns, bool owes, CultureInfo culture)
    {
        var parts = new List<string>
        {
            ResourceText.Format<NotificationsText>(severalRoles ? "Notice.Removed.Roles" : "Notice.Removed.Role", culture, school, role),
        };
        if (groups.Count > 0)
        {
            parts.Add(ResourceText.Format<NotificationsText>("Notice.Removed.Teach", culture, GroupList(groups, culture)));
        }
        if (cancelledCheckIns > 0)
        {
            parts.Add(ResourceText.Plural<NotificationsText>("Notice.Removed.CheckIns", cancelledCheckIns, culture));
        }
        string ending = owes ? " " + ResourceText.Get<NotificationsText>("Notice.Removed.Owes", culture) : "";
        return DisplayNames.Truncate(string.Join(" ", parts), TextLimits.Long - ending.Length) + ending;
    }

    // "A", "A and B", "A, B and C", "A, B, C and 2 more groups".
    private static string GroupList(IReadOnlyList<string> groups, CultureInfo culture)
    {
        var named = groups.Take(GroupsNamed).ToList();
        int more = groups.Count - named.Count;
        if (more > 0)
        {
            return ResourceText.Format<NotificationsText>("Notice.Removed.GroupsAndMore", culture, string.Join(", ", named),
                ResourceText.Plural<NotificationsText>("Notice.Removed.MoreGroups", more, culture));
        }
        return ResourceText.AndList(named, culture);
    }
}
