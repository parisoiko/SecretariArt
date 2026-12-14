using System.ComponentModel.DataAnnotations;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.ViewModels;

public class OrganizationRequestViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterOrganizationName)), StringLength(150, MinimumLength = 2, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.Between)), Display(Name = "Organisation name")]
    public string Name { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseOrganizationType)), Display(Name = "Type")]
    public OrganizationType? Type { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterCity)), StringLength(100, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo))]
    public string City { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterContactEmail)), EmailAddress(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.InvalidEmail)), StringLength(256, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), Display(Name = "Contact email")]
    public string ContactEmail { get; set; } = "";

    [Display(Name = "Contact phone (optional)")]
    [RegularExpression(Messages.PhonePattern, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.InvalidContactPhone))]
    public string? ContactPhone { get; set; }
}

public class JoinViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterInviteCode)), StringLength(20, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), Display(Name = "Invite code")]
    public string InviteCode { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseJoinRole)), Display(Name = "I'm joining as")]
    public MembershipRole? Role { get; set; }
}

public class HomeViewModel
{
    public required string FirstName { get; init; }
    public required IReadOnlyList<Membership> Memberships { get; init; }
    public required IReadOnlyList<Organization> OrganizationRequests { get; init; }

    // Organisation id → join requests waiting for this user's decision (only organisations they administer).
    public required IReadOnlyDictionary<int, int> PendingJoinRequests { get; init; }

    // "Needs your attention": the join requests themselves, newest first, in the organisations this person runs.
    public IReadOnlyList<Membership> JoinRequests { get; init; } = [];

    // "Coming up": today's classes (taught or attended) and payments due soon or overdue.
    public DateOnly Today { get; init; }
    public IReadOnlyList<PersonalSession> TodaysClasses { get; init; } = [];
    public IReadOnlyList<Charge> PaymentsDue { get; init; } = [];

    // Charges somewhere (B6: a removed student still owes what they owe there), so not a newcomer.
    public bool HasCharges { get; init; }

    // Only for platform admins: organisation requests waiting for a decision.
    public int? PlatformRequestsWaiting { get; init; }

    // One card per organisation where this person is live, with their roles there. Grouped by id: each membership
    // carries its own copy of the organisation, so grouping by the object would give one card per role.
    public IReadOnlyList<IGrouping<int, Membership>> ActiveOrganizations =>
        Memberships.Where(m => m.IsLive).GroupBy(m => m.OrganizationId).ToList();

    // Join requests this person sent that are still pending, or were turned down. Named, not "not Active": a removed
    // membership (B6) is no request, and would otherwise show as "Waiting for approval".
    public IReadOnlyList<Membership> WaitingMemberships =>
        Memberships.Where(m => m.Status is MembershipStatus.Pending or MembershipStatus.Rejected).ToList();

    public bool IsPlatformAdmin => PlatformRequestsWaiting != null;

    public bool HasRequests => WaitingMemberships.Count > 0 || OrganizationRequests.Count > 0;

    // Someone with nothing yet gets the welcome; a platform admin has their own work, and someone billed somewhere
    // has payments to see.
    public bool IsNewcomer => ActiveOrganizations.Count == 0 && !IsPlatformAdmin && !HasCharges;
}

public class MembersViewModel
{
    public required Organization Organization { get; init; }
    public required IReadOnlyList<Membership> Pending { get; init; }
    public required IReadOnlyList<Membership> Active { get; init; }

    // The most recent rejections, so an admin can see who was turned away and approve after all.
    public const int RejectedShown = 20;
    public required IReadOnlyList<Membership> Rejected { get; init; }
    public int RejectedTotal { get; init; }

    // The most recent removals (B6): who, which role, when and by whom.
    public const int RemovedShown = 20;
    public required IReadOnlyList<Membership> Removed { get; init; }
    public int RemovedTotal { get; init; }

    public required string InviteLink { get; init; }

    public required SetupProgress Setup { get; init; }

    // One row per person, with a badge for each role they hold here: admins first, then by name.
    public IReadOnlyList<IGrouping<string, Membership>> People => Active
        .GroupBy(m => m.UserId)
        .OrderBy(g => g.Min(m => m.Role)).ThenBy(g => g.First().User!.LastName).ThenBy(g => g.First().User!.FirstName)
        .ToList();

    public int CountWith(MembershipRole role) => Active.Where(m => m.Role == role).Select(m => m.UserId).Distinct().Count();
}

// The remove page's form (B6): the roles ticked to go. Nothing ticked posts nothing, so the list is then empty, and
// the service says what to do.
public class RemoveMemberViewModel
{
    public List<MembershipRole> Roles { get; set => field = value ?? []; } = [];
}

// The "Getting started" checklist on the Members page, hidden once everything is done.
public record SetupProgress(bool RulesSaved, bool HasClassrooms, bool HasCourseWithGroup, bool HasStudents, bool HasEnrolments)
{
    public bool IsComplete => RulesSaved && HasClassrooms && HasCourseWithGroup && HasStudents && HasEnrolments;

    // The checklist in order, each step with the admin section that does it (its key in AdminSections, and its address).
    public IReadOnlyList<SetupStep> Steps =>
    [
        new(RulesSaved, "Setup.Rules", "rules"),
        new(HasClassrooms, "Setup.Classrooms", "classrooms"),
        new(HasCourseWithGroup, "Setup.Courses", "courses"),
        new(HasStudents, "Setup.Students", "members"),
        new(HasEnrolments, "Setup.Enrolments", "enrolments"),
    ];
}

// Label: the key of its words in Resources/AdminText (Greek step 4).
public record SetupStep(bool Done, string Label, string Section);

// The reject page, for a join request or an organisation request: the reason is shown to the person turned down.
public class RejectViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.GiveReason)), StringLength(RejectionReasons.MaxLength, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo))]
    [Display(Name = "Reason")]
    public string Reason { get; set; } = "";

    // Filled in by the controller for display; never posted back.
    public string Heading { get; set; } = "";
    public string Details { get; set; } = "";
    public string CancelUrl { get; set; } = "";
}

// An organisation's own settings, changed by its admins on Settings (email notifications step 8). Optional, so no
// [Required]: an empty office email means replies to the school's emails aren't read (the footer says so).
public class OrganizationSettingsViewModel
{
    [EmailAddress(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.InvalidEmail)), StringLength(Organization.OfficeEmailMaxLength, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo))]
    [Display(Name = "Office email (optional)")]
    // An empty box posts "", which [EmailAddress] would refuse: empty means none. Trimmed here as the service trims
    // it, so the length checked on the form is the length saved.
    public string? OfficeEmail { get; set => field = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); }

    public static OrganizationSettingsViewModel From(Organization organization) => new() { OfficeEmail = organization.OfficeEmail };
}
