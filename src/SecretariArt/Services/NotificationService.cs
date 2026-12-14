using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecretariArt.Data;
using SecretariArt.Extensions;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// One person's notice in a batch (INotificationService.AddEachAsync): each person can be told something different.
public record PersonalNotice(string UserId, Wording Text);

public interface INotificationService
{
    // Adds the notifications to the unit of work; the caller's SaveChanges stores them with the change they describe.
    // For the kinds that are also emailed (NotificationEmails.For), one email per person goes to the outbox in the same
    // unit of work, so a change that is rolled back neither rings the bell nor sends anything. Each email names only
    // this school.
    // email: what to send instead of the email made from the text, for one person only (RemovalNotice's own wording),
    // worded in that person's language (Greek step 7).
    // sendEmail: false for the bell alone, whatever the kind (OrganizationService past its own limit on office email
    // change emails).
    Task AddAsync(IEnumerable<string> userIds, int organizationId, NotificationKind kind, Wording text, string? url,
        Func<CultureInfo, EmailContent>? email = null, bool sendEmail = true);

    // The same for many people at one school, each with their own words (a timetable used from a draft, check-ins
    // cancelled at once): the people, their roles and the school's name are read once for the whole batch. A person
    // named twice gets only the first of their notices.
    Task AddEachAsync(int organizationId, NotificationKind kind, string? url, IEnumerable<PersonalNotice> notices);
    Task<int> UnreadCountAsync(string userId);

    // Whether they have any, read or not: the bell and the page are there for anyone who has (B6: a removed student
    // keeps the notice of their cancelled check-ins).
    Task<bool> HasAnyAsync(string userId);
    Task<List<Notification>> GetAsync(string userId, int take = 50);
    Task MarkAllReadAsync(string userId);
}

// http: the request's own address for links, only when Email:PublicUrl isn't set. That happens only in Development:
// everywhere else the app refuses to start without PublicUrl (EmailSettingsValidator), because a link built from the
// request's Host header could be pointed at another site by whoever sends the request. Without either (the hourly
// billing run in Development) the email names the page without a link.
public class NotificationService(
    SecretariArtDbContext db, TimeProvider clock, IOptions<LocalizationSettings> localization, IEmailOutbox outbox,
    IOptions<EmailSettings> emailSettings, EmailTurnOffTokens turnOffTokens, IHttpContextAccessor? http = null) : INotificationService
{
    public Task AddAsync(
        IEnumerable<string> userIds, int organizationId, NotificationKind kind, Wording text, string? url,
        Func<CultureInfo, EmailContent>? email = null, bool sendEmail = true)
    {
        List<string> people = userIds.Distinct().ToList();
        if (email != null && people.Count > 1)
        {
            throw new ArgumentException("An email written for one person can't go to several.", nameof(email));
        }
        return AddBatchAsync(organizationId, kind, url, people.Select(p => new PersonalNotice(p, text)).ToList(), email, sendEmail);
    }

    public Task AddEachAsync(int organizationId, NotificationKind kind, string? url, IEnumerable<PersonalNotice> notices) =>
        AddBatchAsync(organizationId, kind, url, notices.DistinctBy(n => n.UserId).ToList(), null);

    private async Task AddBatchAsync(
        int organizationId, NotificationKind kind, string? url, List<PersonalNotice> notices, Func<CultureInfo, EmailContent>? email,
        bool sendEmail = true)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        Dictionary<string, CultureInfo> cultures = await CulturesAsync(notices.Select(n => n.UserId).ToList());
        foreach (PersonalNotice notice in notices)
        {
            // Greek step 6 (owner, Q3 A and Q4 A): each person's notice in their own language, stored worded, with the
            // language it was written in (the bell page marks it when the page reads in the other one).
            CultureInfo culture = cultures[notice.UserId];
            db.Notifications.Add(new Notification
            {
                UserId = notice.UserId, OrganizationId = organizationId, Kind = kind,
                Text = DisplayNames.Truncate(notice.Text.In(culture), TextLimits.Long), Language = Languages.Of(culture),
                Url = url, CreatedAt = now,
            });
        }

        if (!sendEmail || NotificationEmails.For(kind) is not NotificationEmail how || notices.Count == 0)
        {
            return;
        }
        List<string> people = notices.Select(n => n.UserId).ToList();
        // Step 5 (owner, Q3 A): someone who turned this kind off gets the bell above but no email. Only for kinds
        // that can be turned off: a stored row for any other kind (there should be none) changes nothing.
        bool canTurnOff = how.Setting.CanTurnOff;
        // Step 9 (technical default 11): only an address its owner has confirmed gets notification emails; the bell
        // above is there either way.
        var recipients = await db.Users.AsNoTracking()
            .Where(u => people.Contains(u.Id) && u.Email != null && u.Email != "" && u.EmailConfirmed)
            .Where(u => !canTurnOff || !db.EmailPreferences.Any(p => p.UserId == u.Id && p.Kind == kind))
            .Select(u => new { u.Id, u.Email, u.FirstName }).ToListAsync();
        if (recipients.Count == 0)
        {
            return;
        }
        var organization = await db.Organizations.AsNoTracking().Where(o => o.Id == organizationId)
            .Select(o => new { o.Name, o.OfficeEmail }).SingleAsync();
        string school = organization.Name;
        // Their roles here, for the footer's "why you got this" (a former student billed after leaving: "you were"),
        // with any the caller is adding in this same save (a new admin row, MakeAdminAsync).
        var memberships = (await db.Memberships.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && people.Contains(m.UserId) &&
                        (m.Status == MembershipStatus.Active || m.RemovedAt != null))
            .Select(m => new { m.UserId, m.Role, m.Status, m.RemovedAt }).ToListAsync())
            .Concat(db.ChangeTracker.Entries<Membership>()
                .Where(e => e.State == EntityState.Added && e.Entity.OrganizationId == organizationId && people.Contains(e.Entity.UserId))
                .Select(e => new { e.Entity.UserId, e.Entity.Role, e.Entity.Status, e.Entity.RemovedAt }))
            .ToList();
        string? siteUrl = SiteUrl();
        // Greek step 7 (owner, Q3 A): the email in the same language as the person's bell, from the same words (or the
        // email's own, Wording.InEmail), but uncut: only the bell's column has a limit. The language goes with the
        // email's words to the outbox (EmailContent.Language), so the worker, which has no request, writes a merged or
        // "more news" email in it too.
        var texts = notices.ToDictionary(n => n.UserId, n => n.Text.InEmail(cultures[n.UserId]));

        foreach (var person in recipients)
        {
            CultureInfo culture = cultures[person.Id];
            EmailContent content = email?.Invoke(culture) ?? Compose(how, school, person.FirstName, texts[person.Id], url, siteUrl, culture,
                memberships.Where(m => m.UserId == person.Id && m.Status == MembershipStatus.Active).Select(m => m.Role).ToList(),
                // A former role: removed once, whatever has happened since (asked again: Pending; turned down: Rejected).
                memberships.Where(m => m.UserId == person.Id && m.Status != MembershipStatus.Active && m.RemovedAt != null).Select(m => m.Role).ToList());
            // Step 8 (owner, Q4 A): the school sends it, and replies go to its office, unless the platform decided or
            // the kind has no Reply-To (the office email's own change). Set here for every email, the caller's own
            // wording (RemovalNotice) too.
            content = content with
            {
                FromSchool = !how.FromPlatform,
                OfficeEmail = how.FromPlatform || how.NoReplyTo ? null : organization.OfficeEmail,
                RepliesNote = how.RepliesNote(school, culture),
                Language = Languages.Of(culture),
            };
            await outbox.QueueAsync(person.Email!, WithSettings(content, how.Setting, kind, person.Id, siteUrl), kind, person.Id, organizationId);
        }
    }

    // The email made from a bell notification, in the reader's language (Greek step 7): the bell's words without the
    // school's name in front (the subject and footer name it), and a link to the bell's page.
    //   Subject: "Athens Drama School: your classes changed"
    //   Body:    "Hello Giorgos," / "Acting I (group A) moved from … to …." / "Your classes are on My schedule:" [button]
    //   Footer:  "You get this email because you're a student at Athens Drama School."
    // In Greek: «Γεια σας,» (no name, owner's Q5 A), the subject «Athens Drama School: άλλαξαν οι ώρες μαθημάτων σας».
    // A bell that starts "Athens Drama School (you left on 1 Sept): …" (a former student's charge) keeps the bracket
    // as a sentence of its own after the rest: "New charge: …. You left on 1 Sept."
    // Every bell sentence starts with the school's name as typed, in both languages, so cutting it off needs no words.
    public static EmailContent Compose(
        NotificationEmail how, string school, string firstName, string text, string? url, string? siteUrl, CultureInfo culture,
        IReadOnlyList<MembershipRole> roles, IReadOnlyList<MembershipRole> formerRoles)
    {
        string body = text;
        string? aside = null;
        if (text.StartsWith($"{school}: ", StringComparison.Ordinal))
        {
            body = text[(school.Length + 2)..];
        }
        else if (text.StartsWith($"{school} (", StringComparison.Ordinal) && text.IndexOf("): ", school.Length, StringComparison.Ordinal) is int close and > 0)
        {
            aside = Capitalised(text[(school.Length + 2)..close], culture) + ".";
            body = text[(close + 3)..];
        }
        body = Capitalised(body, culture) + (aside == null ? "" : " " + aside);

        string lead = how.LeadIn(culture);
        string? link = url != null && siteUrl is { Length: > 0 } ? $"{siteUrl.TrimEnd('/')}{url}" : null;
        return new EmailContent
        {
            Subject = ResourceText.Format<EmailsText>("Notify.Subject", culture, school, how.Subject(culture)),
            Greeting = EmailContent.Greet(firstName, Languages.Of(culture)),
            // Without an address for the site, the page is named without a link.
            Paragraphs = url != null && link == null ? [body, lead + "."] : [body],
            Link = link != null ? new EmailLink(lead, how.OpenIn(culture), link) : null,
            Why = Why(school, roles, formerRoles, how.WhyWithoutRole, culture),
            School = school,
            Language = Languages.Of(culture),
        };
    }

    // The footer's email settings link, and on kinds that can be turned off the link (and one-click headers) that
    // turn off this kind for this person: a token of their own in each email. Without an address for the site,
    // neither (there's nothing to link to). The topic in the email's own language; the key names the setting
    // whatever the language (merging).
    private EmailContent WithSettings(EmailContent content, EmailSetting setting, NotificationKind kind, string userId, string? siteUrl)
    {
        if (siteUrl is not { Length: > 0 })
        {
            return content;
        }
        string site = siteUrl.TrimEnd('/');
        EmailTurnOff? turnOff = null;
        if (setting.CanTurnOff)
        {
            string token = turnOffTokens.Create(userId, kind);
            turnOff = new EmailTurnOff(setting.Words(content.Culture).Topic, EmailLinks.TurnOff(site, token), EmailLinks.OneClick(site, token), setting.Key);
        }
        return content with { SettingsUrl = site + EmailLinks.SettingsPath, TurnOff = turnOff };
    }

    private static string Capitalised(string text, CultureInfo culture) =>
        text.Length == 0 ? text : char.ToUpper(text[0], culture) + text[1..];

    // "You get this email because you're a teacher and student at Athens Drama School." A former student billed after
    // leaving: "because you were a student at …". Someone with no role there, now or before: the kind's own reason
    // (step 7: "because you asked to join …"), or their account. In Greek the roles are quoted labels
    // («Εκπαιδευτικός» και «Σπουδαστής», "τον ρόλο" or "τους ρόλους"), never inflected (owner's Q6 A).
    public static string Why(
        string school, IReadOnlyList<MembershipRole> roles, IReadOnlyList<MembershipRole> formerRoles, string? withoutRole, CultureInfo culture)
    {
        string Named(IReadOnlyList<MembershipRole> list) => DisplayNames.RolesInSentence(list, article: true, culture);
        string Word(string key, params object?[] args) => ResourceText.Format<EmailsText>(key, culture, args);

        if (roles.Count > 0)
        {
            return Word(roles.Distinct().Count() > 1 ? "Notify.Why.Roles" : "Notify.Why.Role", Named(roles), school);
        }
        return formerRoles.Count > 0
            ? Word(formerRoles.Distinct().Count() > 1 ? "Notify.Why.FormerRoles" : "Notify.Why.FormerRole", Named(formerRoles), school)
            : Word(withoutRole != null ? $"Notify.Why.{withoutRole}" : "Notify.Why.Account", school);
    }

    // Each person's language: the one saved on their account, else English (plan, Q3 A: someone who never chose
    // registered before languages, or chose nothing). Never the request's: the admin who pressed may read the other
    // language, and the hourly billing run has no request. With Greek off (Localization:Greek), English for everyone.
    private async Task<Dictionary<string, CultureInfo>> CulturesAsync(List<string> people)
    {
        var cultures = people.Distinct().ToDictionary(p => p, _ => Languages.EnglishCulture);
        if (!localization.Value.Greek || people.Count == 0)
        {
            return cultures;
        }
        var saved = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id) && u.Language != null)
            .Select(u => new { u.Id, u.Language }).ToListAsync();
        foreach (var person in saved)
        {
            cultures[person.Id] = Languages.Culture(person.Language);
        }
        return cultures;
    }

    // Email:PublicUrl, or (Development only, see above) the address of the request being served.
    private string? SiteUrl()
    {
        if (emailSettings.Value.PublicUrl is { Length: > 0 } configured)
        {
            return configured;
        }
        HttpRequest? request = http?.HttpContext?.Request;
        return request == null ? null : $"{request.Scheme}://{request.Host}{request.PathBase}";
    }

    public Task<bool> HasAnyAsync(string userId) => db.Notifications.AnyAsync(n => n.UserId == userId);

    public Task<int> UnreadCountAsync(string userId) =>
        db.Notifications.CountAsync(n => n.UserId == userId && n.ReadAt == null);

    public Task<List<Notification>> GetAsync(string userId, int take = 50) =>
        db.Notifications.AsNoTracking().Include(n => n.Organization)
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Take(take).ToListAsync();

    public async Task MarkAllReadAsync(string userId)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        foreach (Notification notification in await db.Notifications.Where(n => n.UserId == userId && n.ReadAt == null).ToListAsync())
        {
            notification.ReadAt = now;
        }
        await db.SaveChangesAsync();
    }
}
