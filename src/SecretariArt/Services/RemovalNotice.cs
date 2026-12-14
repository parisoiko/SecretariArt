using System.Globalization;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// What a person removed from an organisation is told (B6 step 4, Q6): one bell notification and one email, built from
// the same facts, naming only that school. No reason: the admin types none.
//   Bell:  "Athens Drama School: you're no longer a teacher there. You no longer teach Acting I (group A)." (BellText, in
//          the person's own language: MembershipService words it for them.)
//   Email: "You're no longer a teacher at Athens Drama School" with the same sentences in the body (EmailContent:
//          EmailRenderer makes its HTML and plain-text parts), in the person's language too (Greek step 7: Email is
//          worded by NotificationService once it knows it).
// roles: the roles removed; groups: the groups they no longer teach, titled in each language; cancelledCheckIns:
// their upcoming check-ins the removal cancelled; owes: whether they still owe the school money (then they're pointed
// at My payments); siteUrl: the site's public address for the email's link (none: the email names the page without
// a link).
public sealed record RemovalNotice(
    string School, string FirstName, IReadOnlyList<MembershipRole> Roles, IReadOnlyList<CourseGroup> Groups, int CancelledCheckIns,
    bool Owes, string? SiteUrl)
{
    // A teacher's groups are named up to this many; the rest are counted ("and 2 more groups").
    public const int GroupsNamed = 3;

    public const string PaymentsPath = "/payments";

    public string? BellUrl => Owes ? PaymentsPath : null;

    public static RemovalNotice For(
        string school, string firstName, IReadOnlyList<MembershipRole> roles, IReadOnlyList<CourseGroup> groups, int cancelledCheckIns,
        bool owes, string? siteUrl) =>
        new(school, firstName, roles, groups, cancelledCheckIns, owes, siteUrl);

    private bool SeveralRoles => Roles.Distinct().Count() > 1;

    // The bell in a language.
    public string Bell(CultureInfo culture) =>
        BellText(School, DisplayNames.RolesInSentence(Roles, article: true, culture), SeveralRoles,
            [.. Groups.Select(g => g.Title(culture))], CancelledCheckIns, Owes, culture);

    // The email in a language: the bell's sentences after "You're no longer a teacher at {School}.", whole (the bell's
    // are cut to fit its column).
    public EmailContent Email(CultureInfo culture)
    {
        string Word(string key, params object?[] args) => ResourceText.Format<EmailsText>(key, culture, args);
        string role = DisplayNames.RolesInSentence(Roles, article: true, culture);
        var sentences = new List<string>();
        if (Groups.Count > 0)
        {
            sentences.Add(ResourceText.Format<NotificationsText>("Notice.Removed.Teach", culture,
                GroupList([.. Groups.Select(g => g.Title(culture))], culture)));
        }
        if (CancelledCheckIns > 0)
        {
            sentences.Add(ResourceText.Plural<NotificationsText>("Notice.Removed.CheckIns", CancelledCheckIns, culture));
        }
        string owed = Word("Notify.Lead.Owed");

        string? link = SiteUrl is { Length: > 0 } ? $"{SiteUrl.TrimEnd('/')}{PaymentsPath}" : null;
        string subject = Word(SeveralRoles ? "Removal.Subject.Roles" : "Removal.Subject.Role", role, School);
        string first = subject + "." + string.Concat(sentences.Select(d => " " + d));
        return new EmailContent
        {
            Subject = subject,
            Greeting = EmailContent.Greet(FirstName, Languages.Of(culture)),
            // Without an address for the site, My payments is named without a link.
            Paragraphs = Owes && link == null ? [first, $"{owed}."] : [first],
            Link = Owes && link != null ? new EmailLink(owed, Word("Notify.Open.Payments"), link) : null,
            Why = NotificationService.Why(School, [], Roles, null, culture),
            School = School,
            // The school's own email ("Sent by SecretariArt for …"); NotificationService sets the same when it sends it.
            FromSchool = true,
            Language = Languages.Of(culture),
        };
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
