namespace SecretariArt.Models;

// What a notification is about (email notifications step 4). Every bell notification has one, and so does every email
// in the outbox (OutgoingEmail.Kind): one list for both, so an email can always be traced to the kind of notice it
// came with. Which kinds are also emailed, and how, is NotificationEmails.For (owner, Q1: everything addressed to you
// about your own classes, payments and place at the school; notices about other people stay on the bell).
// Stored as text: never rename a value without a migration that renames the stored rows.
public enum NotificationKind
{
    // Rows from before kinds existed (the migration sets them to this). Bell only.
    General,

    // A class of yours added, moved or taken off the timetable, a timetable used from a draft, or a course or group
    // you're in deleted (ScheduleService, TimetableDraftService, CourseService).
    ClassChanged,

    // You were given a group to teach, or taken off one (CourseService, the group's teacher).
    TeachingChanged,

    // Your check-in to a dated class was cancelled (BookingService.CancelUpcomingAsync).
    CheckInCancelled,

    // A fee of yours is due soon (BillingService.SendRemindersAsync, hourly).
    PaymentReminder,

    // A one-off charge was added to your account (BillingService.AddChargeAsync).
    NewCharge,

    // A payment of yours was recorded: the receipt (BillingService.RecordPaymentAsync).
    PaymentReceived,

    // A payment of yours was removed, so it's owed again (BillingService.DeletePaymentAsync).
    PaymentRemoved,

    // A charge of yours was waived (BillingService.WaiveChargeAsync).
    ChargeWaived,

    // You're no longer a member there (MembershipService.RemoveAsync; the email is RemovalNotice's).
    Removed,

    // You were made an admin there (MembershipService.MakeAdminAsync).
    MadeAdmin,

    // About someone else, to a school's other admins ("Eleni made Maria an admin", "… removed … as a teacher"). Bell only.
    AdminNotice,
}
