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

    // A fee of yours was due yesterday (or a few days ago) and is still unpaid: one notice per charge and due date
    // (BillingService.SendOverdueNoticesAsync, hourly from 08:00 school time; owner, Q6 A).
    PaymentOverdue,

    // A one-off charge was added to your account (BillingService.AddChargeAsync).
    NewCharge,

    // A payment of yours was recorded: the receipt (BillingService.RecordPaymentAsync).
    PaymentReceived,

    // A payment of yours was removed, so it's owed again (BillingService.DeletePaymentAsync).
    PaymentRemoved,

    // A charge of yours was waived (BillingService.WaiveChargeAsync).
    ChargeWaived,

    // Your request to join a school as a teacher or student was approved, or turned down with the admin's reason
    // (MembershipService.ApproveAsync and RejectAsync).
    JoinApproved,
    JoinTurnedDown,

    // You're no longer a member there (MembershipService.RemoveAsync; the email is RemovalNotice's).
    Removed,

    // You were made an admin there (MembershipService.MakeAdminAsync).
    MadeAdmin,

    // Your request to register an organisation was approved (you're its admin) or turned down with the platform admin's
    // reason (OrganizationService). The notification's OrganizationId is the requested organisation's, also when it
    // was turned down: its row stays (Status Rejected), so the email still names one organisation, and the outbox's
    // per-person-and-school rules (the daily limit, grouping) work as for any other school.
    OrganizationApproved,
    OrganizationTurnedDown,

    // The school's office email (where replies to its emails go) was set, changed or removed by another admin
    // (OrganizationService.SaveOfficeEmailAsync, email notifications step 8 review). To the school's other admins.
    OfficeEmailChanged,

    // About someone else, to a school's other admins ("Eleni made Maria an admin", "… removed … as a teacher"). Bell only.
    AdminNotice,
}
