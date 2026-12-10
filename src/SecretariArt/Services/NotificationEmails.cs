using SecretariArt.Models;

namespace SecretariArt.Services;

// How a kind of notification is emailed (email notifications step 4). Subject: what follows the school's name
// ("Athens Drama School: your classes changed"). Page: the page its link opens, named in the sentence before the
// button ("Your classes are on My schedule") and on the button ("Open My schedule"). Rewrites: words in the bell text
// that the email's link replaces (the bell's own pointer to the page, "It's in your Schedule."), each with what the
// email says instead.
// Setting: how the kind appears in a person's email settings (My account), and whether they can turn it off.
public record NotificationEmail(string Subject, string Lead, string Page, EmailSetting Setting)
{
    public IReadOnlyList<(string Bell, string Email)> Rewrites { get; init; } = [];

    // When it leaves the outbox (step 6).
    public EmailTiming Timing { get; init; } = EmailTiming.AtOnce;

    // Sent even past the daily limit (EmailDigest.DailyLimit), with its own words (step 6 review): the one notice of
    // leaving a school or becoming an admin there must not be swapped for "more news under the bell". Not counted
    // towards the limit either, so the "more news" email always comes before anything is held back.
    public bool PastTheLimit { get; init; }

    // The footer's "why you got this" for someone who holds no role at the school, now or before (step 7): "You get
    // this email because you asked to join {0}." ({0}: the school). Without it: "because of your account at {0}".
    public string? WhyWithoutRole { get; init; }

    // The platform decided, not the school (step 8): an organisation request approved or turned down. Sent as
    // "SecretariArt" with no Reply-To, like an account email; every other kind is the school's own ("{School} via
    // SecretariArt", replies to its office).
    public bool FromPlatform { get; init; }

    // From the school, but with no Reply-To (step 8 review): the alert that the office email changed must not reply
    // to the new address, which is the very thing it warns about (whoever took over an admin's session would get the
    // "was this you?" answers). RepliesNote: the footer's line instead of "Replies go to the office at …" ({School}:
    // the school's name).
    public bool NoReplyTo { get; init; }
    public string? RepliesNote { get; init; }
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

// One line of the email settings on My account (email notifications step 5, owner's Q3 A).
// Label: the box's or the list's words ("Class changes"). Topic: what the emails are about, after "emails about"
// ("Turn off emails about class changes", in the footer and on the turn-off page). Note: when they come, under the
// box. CanTurnOff: class emails and receipts can be turned off; payment reminders, new charges and account and
// membership emails can't (the school counts on them reaching the person). The bell keeps everything either way.
public record EmailSetting(string Label, string Topic, string Note, bool CanTurnOff);

public static class NotificationEmails
{
    // Which kinds also go by email (owner, Q1 A): everything addressed to a person about their own classes, payments
    // and place at the school. Null: bell only (notices about other people, and old rows from before kinds).
    // Every kind must be named here: a new one throws until someone decides (NotificationKindTests checks them all).
    public static NotificationEmail? For(NotificationKind kind) => kind switch
    {
        NotificationKind.ClassChanged => new("your classes changed", "Your classes are on", Schedule,
            new("Class changes", "class changes", "A class of yours is added, moved or taken off the timetable.", CanTurnOff: true))
        {
            Timing = EmailTiming.Grouped,
        },
        NotificationKind.TeachingChanged => new("the groups you teach changed", "Your classes are on", Schedule,
            new("Groups you teach", "the groups you teach", "You're given a group to teach, or taken off one.", CanTurnOff: true))
        {
            Rewrites = [(" It's in your Schedule.", "")],
            Timing = EmailTiming.Grouped,
        },
        // One per person and school for everything one change cancelled (owner's decision, step 4 review).
        NotificationKind.CheckInCancelled => new("cancelled check-ins", "To check in to another class, open", Schedule,
            new("Cancelled check-ins", "cancelled check-ins", "A class you checked in to is moved or cancelled.", CanTurnOff: true))
        {
            Rewrites = [(": check in to another class on your Schedule.", "."), (": check in to other classes on your Schedule.", ".")],
            // A class moved with a check-in on it: the move and the cancelled check-in go in one email.
            Timing = EmailTiming.Grouped,
        },
        NotificationKind.PaymentReminder => new("a payment is due soon", "Your fees and payments are on", Payments,
            new("Payment reminders", "payments due soon", "A few days before a fee of yours is due.", CanTurnOff: false))
        {
            Timing = EmailTiming.Daytime,
        },
        // Q6 A: one notice the morning after the due date, then nothing more. Can't be turned off (Q3 A); counted towards
        // the daily limit like the reminder (it is one email a charge, made by the hourly run).
        NotificationKind.PaymentOverdue => new("a payment is overdue", "Your fees and payments are on", Payments,
            new("Overdue payments", "overdue payments", "The morning after a fee of yours was due, if it's still unpaid.", CanTurnOff: false))
        {
            Timing = EmailTiming.Daytime,
        },
        NotificationKind.NewCharge => new("a new charge", "Your fees and payments are on", Payments,
            new("New charges", "new charges", "A one-off charge is added to your account.", CanTurnOff: false))
        {
            Timing = EmailTiming.Daytime,
        },
        NotificationKind.PaymentReceived => new("payment received", "Your fees and payments are on", Payments,
            new("Receipts", "payments received", "A payment of yours is recorded.", CanTurnOff: true))
        {
            Timing = EmailTiming.Daytime,
        },
        // Money is owed again: like a new charge, it can't be turned off.
        NotificationKind.PaymentRemoved => new("a payment was removed", "Your fees and payments are on", Payments,
            new("Removed payments", "removed payments", "A payment of yours is taken off, so the fee is owed again.", CanTurnOff: false))
        {
            Timing = EmailTiming.Daytime,
        },
        // Good news about money, like a receipt: it can be turned off with them.
        NotificationKind.ChargeWaived => new("a charge was waived", "Your fees and payments are on", Payments,
            new("Waived charges", "waived charges", "A charge of yours is waived.", CanTurnOff: true))
        {
            Timing = EmailTiming.Daytime,
        },
        // The email itself is RemovalNotice's (passed to AddAsync); this is only its fallback wording.
        NotificationKind.Removed => new("your place changed", "What you still owe there is on", Payments,
            new("Leaving a school", "leaving a school", "You're no longer a student, teacher or admin at a school.", CanTurnOff: false))
        {
            PastTheLimit = true,
        },
        NotificationKind.MadeAdmin => new("you're now an admin", "To manage the school, open", "Members",
            new("Becoming an admin", "becoming an admin", "You're made an admin at a school.", CanTurnOff: false))
        {
            PastTheLimit = true,
        },
        // Step 7: a request decided. Membership and account emails (Q3 A: can't be turned off), one by one (Q2 A). Both
        // outcomes of a request share one line on My account. The link opens Home, which lists the person's schools and
        // requests (with the reason). Approved: like becoming an admin, never held back by the daily limit. Turned
        // down: counted and held back like any other (security review): its text is the admin's own, and someone can
        // register a stranger's address, ask to join and be turned down again every ten minutes, so an admin could
        // otherwise send that address unlimited emails in their own words. (Email confirmation, step 9, is the cure.)
        NotificationKind.JoinApproved => new("your request to join was approved", Home.Lead, Home.Page, JoinRequests)
        {
            PastTheLimit = true,
        },
        NotificationKind.JoinTurnedDown => new("your request to join was turned down", Home.Lead, Home.Page, JoinRequests)
        {
            WhyWithoutRole = "You get this email because you asked to join {0}.",
        },
        NotificationKind.OrganizationApproved => new("your organisation was approved", Home.Lead, Home.Page, OrganizationRequests)
        {
            PastTheLimit = true,
            FromPlatform = true,
        },
        NotificationKind.OrganizationTurnedDown => new("your organisation request was turned down", Home.Lead, Home.Page, OrganizationRequests)
        {
            WhyWithoutRole = "You get this email because you asked to register {0} on SecretariArt.",
            FromPlatform = true,
        },
        // Step 8 review (decided overnight for the owner, to confirm): whoever holds the office email reads every reply
        // to the school's emails, so a change is news every other admin gets, like becoming an admin: it can't be
        // turned off and the daily limit never holds it back.
        NotificationKind.OfficeEmailChanged => new("the office email changed", "To check the school's settings, open", "Settings",
            new("Office email changes", "office email changes", "Another admin of your school changes where replies to its emails go.", CanTurnOff: false))
        {
            PastTheLimit = true,
            NoReplyTo = true,
            RepliesNote = "Replies to this email aren't read: check the office email on {School}'s Settings page.",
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

    private const string Schedule = "My schedule", Payments = "My payments";

    // Step 7: Home lists the person's schools (with their pages) and their requests, a turned-down one with its reason.
    // Properties, not fields: Settings above is built from For when the class is first used, before any field below it.
    private static (string Lead, string Page) Home => ("Your schools and requests are on", "your Home page");

    private static EmailSetting JoinRequests =>
        new("Requests to join a school", "requests to join a school", "Your request to join a school is approved or turned down.", CanTurnOff: false);

    private static EmailSetting OrganizationRequests =>
        new("Organisation requests", "organisation requests", "Your request to register an organisation is approved or turned down.", CanTurnOff: false);
}
