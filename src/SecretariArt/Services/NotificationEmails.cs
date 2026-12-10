using SecretariArt.Models;

namespace SecretariArt.Services;

// How a kind of notification is emailed (email notifications step 4). Subject: what follows the school's name
// ("Athens Drama School: your classes changed"). Page: the page its link opens, named in the sentence before the
// button ("Your classes are on My schedule") and on the button ("Open My schedule"). Rewrites: words in the bell text
// that the email's link replaces (the bell's own pointer to the page, "It's in your Schedule."), each with what the
// email says instead.
public record NotificationEmail(string Subject, string Lead, string Page)
{
    public IReadOnlyList<(string Bell, string Email)> Rewrites { get; init; } = [];
}

public static class NotificationEmails
{
    // Which kinds also go by email (owner, Q1 A): everything addressed to a person about their own classes, payments
    // and place at the school. Null: bell only (notices about other people, and old rows from before kinds).
    // Every kind must be named here: a new one throws until someone decides (NotificationKindTests checks them all).
    public static NotificationEmail? For(NotificationKind kind) => kind switch
    {
        NotificationKind.ClassChanged => new("your classes changed", "Your classes are on", Schedule),
        NotificationKind.TeachingChanged => new("the groups you teach changed", "Your classes are on", Schedule)
        {
            Rewrites = [(" It's in your Schedule.", "")],
        },
        // One per person and school for everything one change cancelled (owner's decision, step 4 review).
        NotificationKind.CheckInCancelled => new("cancelled check-ins", "To check in to another class, open", Schedule)
        {
            Rewrites = [(": check in to another class on your Schedule.", "."), (": check in to other classes on your Schedule.", ".")],
        },
        NotificationKind.PaymentReminder => new("a payment is due soon", "Your fees and payments are on", Payments),
        NotificationKind.NewCharge => new("a new charge", "Your fees and payments are on", Payments),
        NotificationKind.PaymentReceived => new("payment received", "Your fees and payments are on", Payments),
        NotificationKind.PaymentRemoved => new("a payment was removed", "Your fees and payments are on", Payments),
        NotificationKind.ChargeWaived => new("a charge was waived", "Your fees and payments are on", Payments),
        // The email itself is RemovalNotice's (passed to AddAsync); this is only its fallback wording.
        NotificationKind.Removed => new("your place changed", "What you still owe there is on", Payments),
        NotificationKind.MadeAdmin => new("you're now an admin", "To manage the school, open", "Members"),
        NotificationKind.General or NotificationKind.AdminNotice => null,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind,
            "Decide whether this kind of notification is emailed, in NotificationEmails.For."),
    };

    public static bool IsEmailed(NotificationKind kind) => For(kind) != null;

    private const string Schedule = "My schedule", Payments = "My payments";
}
