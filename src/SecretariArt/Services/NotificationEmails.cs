using System.Globalization;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// How a kind of notification is emailed (email notifications step 4), its words in EmailsText (Greek step 7: worded
// in each person's own language when the email is made). Key: the kind's name, for its subject after the school's
// name (Notify.{Key}.Subject: "Athens Drama School: your classes changed"). Lead: the sentence before the button
// naming the page (Notify.Lead.{Lead}: "Your classes are on My schedule"). Page: the button (Notify.Open.{Page}:
// "Open My schedule"). A bell that points at its page ("It's in your Schedule.") gives the email its own words
// without the pointer (Wording.Of(bell, email)).
// Setting: how the kind appears in a person's email settings (My account), and whether they can turn it off.
public record NotificationEmail(string Key, string Lead, string Page, EmailSetting Setting)
{
    public string Subject(CultureInfo culture) => Word($"Notify.{Key}.Subject", culture);

    public string LeadIn(CultureInfo culture) => Word($"Notify.Lead.{Lead}", culture);

    public string OpenIn(CultureInfo culture) => Word($"Notify.Open.{Page}", culture);

    // When it leaves the outbox (step 6).
    public EmailTiming Timing { get; init; } = EmailTiming.AtOnce;

    // Sent even past the daily limit (EmailDigest.DailyLimit), with its own words (step 6 review): the one notice of
    // leaving a school or becoming an admin there must not be swapped for "more news under the bell". Not counted
    // towards the limit either, so the "more news" email always comes before anything is held back.
    public bool PastTheLimit { get; init; }

    // The footer's "why you got this" for someone who holds no role at the school, now or before (step 7), as
    // Notify.Why.{WhyWithoutRole} with the school as {0}: "You get this email because you asked to join {0}." Without
    // it: "because of your account at {0}" (Notify.Why.Account).
    public string? WhyWithoutRole { get; init; }

    // The platform decided, not the school (step 8): an organisation request approved or turned down. Sent as
    // "SecretariArt" with no Reply-To, like an account email; every other kind is the school's own ("{School} via
    // SecretariArt", replies to its office).
    public bool FromPlatform { get; init; }

    // From the school, but with no Reply-To (step 8 review): the alert that the office email changed must not reply
    // to the new address, which is the very thing it warns about (whoever took over an admin's session would get the
    // "was this you?" answers). The footer's line instead of "Replies go to the office at …" is Notify.{Key}.Replies
    // ({0}: the school's name).
    public bool NoReplyTo { get; init; }

    public string? RepliesNote(string school, CultureInfo culture) =>
        NoReplyTo ? ResourceText.Format<EmailsText>($"Notify.{Key}.Replies", culture, school) : null;

    private static string Word(string key, CultureInfo culture) => ResourceText.Get<EmailsText>(key, culture);
}

// When an email leaves the outbox (email notifications step 6).
// AtOnce: on the worker's next run (account and membership emails, and anything without a kind).
// Grouped: class changes (owner, Q2 A). It waits Email:GroupMinutes (about 10) from the first change, and every class
// change for the same person at the same school in that time goes out with it, as one email.
// Daytime: payment emails. Made at night (the hourly billing run, or an admin working late), they wait until 08:00
// school time (EmailOutbox.Daytime); class changes never wait for the morning (a 09:00 class moved at 07:30 matters).
public enum EmailTiming
{
    AtOnce,
    Grouped,
    Daytime
}

// One line of the email settings on My account (email notifications step 5, owner's Q3 A), named by Key.
// Label: the box's or the list's words ("Class changes"). Topic: what the emails are about, after "emails about"
// ("Turn off emails about class changes", in the footer and on the turn-off page). Note: when they come, under the
// box. CanTurnOff: class emails and receipts can be turned off; payment reminders, new charges and account and
// membership emails can't (the school counts on them reaching the person). The bell keeps everything either way.
public record EmailSetting(string Key, bool CanTurnOff)
{
    // The words in a language (EmailsText, Setting.{Key}.Label, .Topic and .Note): My account and the turn-off page
    // pass the page's culture (Greek step 2), an email its reader's (step 7).
    public (string Label, string Topic, string Note) Words(CultureInfo culture) =>
        (Word("Label", culture), Word("Topic", culture), Word("Note", culture));

    private string Word(string part, CultureInfo culture) => ResourceText.Get<EmailsText>($"Setting.{Key}.{part}", culture);
}

public static class NotificationEmails
{
    // Which kinds also go by email (owner, Q1 A): everything addressed to a person about their own classes, payments
    // and place at the school. Null: bell only (notices about other people, and old rows from before kinds).
    // Every kind must be named here: a new one throws until someone decides (NotificationKindTests checks them all).
    public static NotificationEmail? For(NotificationKind kind) => kind switch
    {
        NotificationKind.ClassChanged => new(nameof(NotificationKind.ClassChanged), "Schedule", Schedule, new("ClassChanges", CanTurnOff: true))
        {
            Timing = EmailTiming.Grouped,
        },
        // The bell's "It's in your Schedule." is left out of the email (CourseService gives it its own words).
        NotificationKind.TeachingChanged => new(nameof(NotificationKind.TeachingChanged), "Schedule", Schedule,
            new("TeachingChanges", CanTurnOff: true))
        {
            Timing = EmailTiming.Grouped,
        },
        // One per person and school for everything one change cancelled (owner's decision, step 4 review). The bell's
        // "check in to another class on your Schedule" is the email's lead instead (BookingService's email words).
        NotificationKind.CheckInCancelled => new(nameof(NotificationKind.CheckInCancelled), "CheckIn", Schedule,
            new("CheckInsCancelled", CanTurnOff: true))
        {
            // A class moved with a check-in on it: the move and the cancelled check-in go in one email.
            Timing = EmailTiming.Grouped,
        },
        NotificationKind.PaymentReminder => new(nameof(NotificationKind.PaymentReminder), "Payments", Payments,
            new("PaymentReminders", CanTurnOff: false))
        {
            Timing = EmailTiming.Daytime,
        },
        // Q6 A: one notice the morning after the due date, then nothing more. Can't be turned off (Q3 A); counted towards
        // the daily limit like the reminder (it is one email a charge, made by the hourly run).
        NotificationKind.PaymentOverdue => new(nameof(NotificationKind.PaymentOverdue), "Payments", Payments,
            new("OverduePayments", CanTurnOff: false))
        {
            Timing = EmailTiming.Daytime,
        },
        NotificationKind.NewCharge => new(nameof(NotificationKind.NewCharge), "Payments", Payments, new("NewCharges", CanTurnOff: false))
        {
            Timing = EmailTiming.Daytime,
        },
        NotificationKind.PaymentReceived => new(nameof(NotificationKind.PaymentReceived), "Payments", Payments, new("Receipts", CanTurnOff: true))
        {
            Timing = EmailTiming.Daytime,
        },
        // Money is owed again: like a new charge, it can't be turned off.
        NotificationKind.PaymentRemoved => new(nameof(NotificationKind.PaymentRemoved), "Payments", Payments,
            new("RemovedPayments", CanTurnOff: false))
        {
            Timing = EmailTiming.Daytime,
        },
        // Good news about money, like a receipt: it can be turned off with them.
        NotificationKind.ChargeWaived => new(nameof(NotificationKind.ChargeWaived), "Payments", Payments, new("WaivedCharges", CanTurnOff: true))
        {
            Timing = EmailTiming.Daytime,
        },
        // The email itself is RemovalNotice's (passed to AddAsync); this is only its fallback wording.
        NotificationKind.Removed => new(nameof(NotificationKind.Removed), "Owed", Payments, new("LeavingSchool", CanTurnOff: false))
        {
            PastTheLimit = true,
        },
        NotificationKind.MadeAdmin => new(nameof(NotificationKind.MadeAdmin), "Members", "Members", new("BecomingAdmin", CanTurnOff: false))
        {
            PastTheLimit = true,
        },
        // Step 7: a request decided. Membership and account emails (Q3 A: can't be turned off), one by one (Q2 A). Both
        // outcomes of a request share one line on My account. The link opens Home, which lists the person's schools and
        // requests (with the reason). Approved: like becoming an admin, never held back by the daily limit. Turned
        // down: counted and held back like any other (security review): its text is the admin's own, and someone can
        // register a stranger's address, ask to join and be turned down again every ten minutes, so an admin could
        // otherwise send that address unlimited emails in their own words. (Email confirmation, step 9, is the cure.)
        NotificationKind.JoinApproved => new(nameof(NotificationKind.JoinApproved), Home, Home, JoinRequests)
        {
            PastTheLimit = true,
        },
        NotificationKind.JoinTurnedDown => new(nameof(NotificationKind.JoinTurnedDown), Home, Home, JoinRequests)
        {
            WhyWithoutRole = "AskedToJoin",
        },
        NotificationKind.OrganizationApproved => new(nameof(NotificationKind.OrganizationApproved), Home, Home, OrganizationRequests)
        {
            PastTheLimit = true,
            FromPlatform = true,
        },
        NotificationKind.OrganizationTurnedDown => new(nameof(NotificationKind.OrganizationTurnedDown), Home, Home, OrganizationRequests)
        {
            WhyWithoutRole = "AskedToRegister",
            FromPlatform = true,
        },
        // Step 8 review (decided overnight for the owner, to confirm): whoever holds the office email reads every reply
        // to the school's emails, so a change is news every other admin gets, like becoming an admin: it can't be
        // turned off and the daily limit never holds it back.
        NotificationKind.OfficeEmailChanged => new(nameof(NotificationKind.OfficeEmailChanged), "Settings", "Settings",
            new("OfficeEmailChanges", CanTurnOff: false))
        {
            PastTheLimit = true,
            NoReplyTo = true,
        },
        NotificationKind.General or NotificationKind.AdminNotice => null,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind,
            "Decide whether this kind of notification is emailed, in NotificationEmails.For."),
    };

    public static bool IsEmailed(NotificationKind kind) => For(kind) != null;

    // When its email leaves the outbox (step 6); at once for kinds that aren't emailed (queued with their own words).
    public static EmailTiming Timing(NotificationKind kind) => For(kind)?.Timing ?? EmailTiming.AtOnce;

    // Whether its email goes even past the daily limit (step 6 review: leaving a school, becoming an admin).
    public static bool GoesPastTheLimit(NotificationKind kind) => For(kind)?.PastTheLimit == true;

    // Whether a person may turn this kind of email off (owner, Q3 A). False for every kind that isn't emailed.
    public static bool CanTurnOff(NotificationKind kind) => For(kind)?.Setting.CanTurnOff == true;

    // Every emailed kind with its setting, in the enum's order: the list on My account.
    public static IReadOnlyList<(NotificationKind Kind, EmailSetting Setting)> Settings { get; } =
        [.. Enum.GetValues<NotificationKind>().Select(k => (Kind: k, How: For(k))).Where(k => k.How != null).Select(k => (k.Kind, k.How!.Setting))];

    // An emailed kind by its stored name, as the settings form posts it; null for anything else. Names only (never
    // numbers, which Enum.TryParse would also take), so a crafted value is either one of the listed kinds or refused.
    public static NotificationKind? Named(string? name) =>
        Settings.Where(s => string.Equals(s.Kind.ToString(), name, StringComparison.Ordinal)).Select(s => (NotificationKind?)s.Kind).FirstOrDefault();

    // The pages an email's button opens (Notify.Open.{Page}) and its lead names (Notify.Lead.{Lead}). Step 7: Home
    // lists the person's schools (with their pages) and their requests, a turned-down one with its reason.
    // Constants and properties, not fields: Settings above is built from For when the class is first used, before any
    // field below it.
    private const string Schedule = "Schedule", Payments = "Payments", Home = "Home";

    private static EmailSetting JoinRequests =>
        new("JoinRequests", CanTurnOff: false);

    private static EmailSetting OrganizationRequests =>
        new("OrganizationRequests", CanTurnOff: false);
}
