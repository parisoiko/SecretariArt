using System.ComponentModel.DataAnnotations;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.ViewModels;

public class RulesViewModel : IValidatableObject
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseTeachingDay)), MinLength(1, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseTeachingDay)), Display(Name = "Teaching days")]
    // With no day ticked the form sends no Days, and the binding then sets null: keep an empty list, so MinLength
    // reports it.
    public List<TeachingDays> Days { get; set => field = value ?? []; } = [];

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterDayStart)), Display(Name = "Day starts")]
    public TimeOnly? DayStarts { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterDayEnd)), Display(Name = "Day ends")]
    public TimeOnly? DayEnds { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseSlotStep)), Display(Name = "Sessions start every")]
    [Choice]
    public int? SlotMinutes { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterShortestSession)), Range(5, 600, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.MinutesBetween))]
    [Display(Name = "Shortest session (minutes)")]
    public int? MinSessionMinutes { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterLongestSession)), Range(5, 600, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.MinutesBetween))]
    [Display(Name = "Longest session (minutes)")]
    public int? MaxSessionMinutes { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterFewestSessions)), Range(1, 14, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.NumberBetween))]
    [Display(Name = "Fewest sessions per week")]
    public int? MinSessionsPerWeek { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterMostSessions)), Range(1, 14, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.NumberBetween))]
    [Display(Name = "Most sessions per week")]
    public int? MaxSessionsPerWeek { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterChangeover)), Range(0, 120, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.MinutesBetween))]
    [Display(Name = "Changeover between sessions in a room (minutes)")]
    public int? BreakBetweenSessionsMinutes { get; set; }

    [Range(1, 16, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.HoursBetweenOrEmpty))]
    [Display(Name = "Most teaching hours per teacher per day (optional)")]
    public int? MaxTeachingHoursPerDay { get; set; }

    [Display(Name = "Term starts (optional)")]
    public DateOnly? TermStarts { get; set; }

    [Display(Name = "Term ends (optional)")]
    public DateOnly? TermEnds { get; set; }

    public static RulesViewModel From(OrganizationRules rules) => new()
    {
        Days = DisplayNames.AllDays.Where(d => rules.TeachingDays.HasFlag(d)).ToList(),
        DayStarts = rules.DayStarts,
        DayEnds = rules.DayEnds,
        SlotMinutes = rules.SlotMinutes,
        MinSessionMinutes = rules.MinSessionMinutes,
        MaxSessionMinutes = rules.MaxSessionMinutes,
        MinSessionsPerWeek = rules.MinSessionsPerWeek,
        MaxSessionsPerWeek = rules.MaxSessionsPerWeek,
        BreakBetweenSessionsMinutes = rules.BreakBetweenSessionsMinutes,
        MaxTeachingHoursPerDay = rules.MaxTeachingHoursPerDay,
        TermStarts = rules.TermStarts,
        TermEnds = rules.TermEnds,
    };

    public RulesInput ToInput() => new(
        Days.Aggregate(TeachingDays.None, (all, d) => all | d), DayStarts!.Value, DayEnds!.Value, SlotMinutes!.Value,
        MinSessionMinutes!.Value, MaxSessionMinutes!.Value, MinSessionsPerWeek!.Value, MaxSessionsPerWeek!.Value,
        BreakBetweenSessionsMinutes!.Value, MaxTeachingHoursPerDay, TermStarts, TermEnds);

    // The comparisons between fields, shown next to the field concerned (the service checks them again).
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (DayStarts.HasValue && DayEnds.HasValue && DayEnds <= DayStarts)
        {
            yield return new(Messages.DayEndsAfterStart, [nameof(DayEnds)]);
        }
        if (MinSessionMinutes > MaxSessionMinutes)
        {
            yield return new(Messages.LongestNotShorter, [nameof(MaxSessionMinutes)]);
        }
        if (MinSessionsPerWeek > MaxSessionsPerWeek)
        {
            yield return new(Messages.MostNotFewer, [nameof(MaxSessionsPerWeek)]);
        }
        if (TermStarts.HasValue != TermEnds.HasValue)
        {
            yield return new(Messages.BothTermDates, [TermStarts.HasValue ? nameof(TermEnds) : nameof(TermStarts)]);
        }
        else if (TermEnds <= TermStarts)
        {
            yield return new(Messages.TermEndsAfterStart, [nameof(TermEnds)]);
        }
    }
}

public class ClassroomViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.NameClassroom)), StringLength(100, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo))]
    [Display(Name = "Name")]
    public string Name { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterRoomCapacity)), Range(1, 1000, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.PeopleBetween))]
    [Display(Name = "Capacity (people)")]
    public int? Capacity { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseFloor)), Display(Name = "Floor")]
    public FloorType? Floor { get; set; } = FloorType.Standard;

    [Display(Name = "Features")]
    // Never null: with no box ticked the browser sends nothing, and Blazor's form binding then sets the list to null.
    public List<RoomFeatures> Features { get; set => field = value ?? []; } = [];

    [Display(Name = "Step-free access")]
    public bool StepFreeAccess { get; set; }

    [StringLength(500, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), Display(Name = "Notes (optional)")]
    public string? Notes { get; set; }

    public static ClassroomViewModel From(Classroom classroom) => new()
    {
        Name = classroom.Name, Capacity = classroom.Capacity, Floor = classroom.Floor,
        Features = classroom.Features.Split().ToList(), StepFreeAccess = classroom.StepFreeAccess, Notes = classroom.Notes,
    };

    public ClassroomInput ToInput() =>
        new(Name, Capacity!.Value, Floor!.Value, Combine(Features), StepFreeAccess, Notes);

    public static RoomFeatures Combine(IEnumerable<RoomFeatures> features) =>
        features.Aggregate(RoomFeatures.None, (all, f) => all | f);
}

public class CourseViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.NameCourse)), StringLength(150, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo))]
    [Display(Name = "Name")]
    public string Name { get; set; } = "";

    [StringLength(500, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), Display(Name = "Description (optional)")]
    public string? Description { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterSessionLength)), Range(5, 600, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.MinutesBetween))]
    [Display(Name = "Session length (minutes)")]
    public int? SessionMinutes { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterSessionsPerWeek)), Range(1, 14, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.NumberBetween))]
    [Display(Name = "Sessions per week")]
    public int? SessionsPerWeek { get; set; }

    // Never null, as ClassroomViewModel.Features.
    [Display(Name = "The room needs")]
    public List<RoomFeatures> RequiredFeatures { get; set => field = value ?? []; } = [];

    [Display(Name = "Teachers who can teach it")]
    public List<string> TeacherIds { get; set => field = value ?? []; } = [];

    public static CourseViewModel From(Course course) => new()
    {
        Name = course.Name, Description = course.Description, SessionMinutes = course.SessionMinutes,
        SessionsPerWeek = course.SessionsPerWeek, RequiredFeatures = course.RequiredFeatures.Split().ToList(),
        TeacherIds = course.Teachers.Select(t => t.TeacherId).ToList(),
    };

    public CourseInput ToInput() => new(Name, Description, SessionMinutes!.Value, SessionsPerWeek!.Value,
        ClassroomViewModel.Combine(RequiredFeatures), TeacherIds);
}

public class GroupViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.NameGroup)), StringLength(50, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo))]
    [Display(Name = "Group name")]
    public string Name { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterPlaces)), Range(1, 500, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.StudentsBetween))]
    [Display(Name = "Places")]
    public int? Capacity { get; set; }

    [Display(Name = "Teacher")]
    public string? TeacherId { get; set; }

    public GroupInput ToInput() => new(Name, Capacity!.Value, string.IsNullOrEmpty(TeacherId) ? null : TeacherId);
}

public class BundleViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.NameBundle)), StringLength(150, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo))]
    [Display(Name = "Name")]
    public string Name { get; set; } = "";

    [StringLength(500, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), Display(Name = "Description (optional)")]
    public string? Description { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseCourse)), MinLength(1, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseCourse)), Display(Name = "Courses")]
    // Never null, as ClassroomViewModel.Features: MinLength then says "choose at least one".
    public List<int> CourseIds { get; set => field = value ?? []; } = [];

    public BundleInput ToInput() => new(Name, Description, CourseIds);
}

public class EnrolmentsViewModel
{
    public required IReadOnlyList<StudentEnrolments> Students { get; init; }
    public required int CourseCount { get; init; }
    public string? Search { get; init; }
}

public class StudentEnrolmentsViewModel
{
    public required StudentEnrolments Student { get; init; }
    public required IReadOnlyList<CourseOverview> Courses { get; init; }
    public required IReadOnlyList<Bundle> Bundles { get; init; }

    // Group names used in more than one course (e.g. "A"), offered as "keep them in group …" for bundles.
    public IEnumerable<string> SharedGroupNames => Courses
        .SelectMany(c => c.Course.Groups.Select(g => g.Name))
        .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
        .Where(g => g.Count() > 1).Select(g => g.Key).Order();
}
