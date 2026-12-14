using System.ComponentModel.DataAnnotations;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.ViewModels;

// One block in a week calendar. Tone picks the colour (an organisation, or a kind of class); Alert marks a clash in
// red and Note something to check in amber; both also say it in words, never by colour alone. Compact is the one detail
// line a block under 90 minutes has room for (default: Line2).
public record WeekBlock(
    DayOfWeek Day, TimeOnly Starts, TimeOnly Ends, string Title, string? Line2, string? Line3, string? Url,
    int Tone = 0, string? Alert = null, string? Note = null, string? Compact = null)
{
    // Its colour, and red for a clash or amber for a note: the classes shared by the grid and the agenda list.
    public string StateClasses => DisplayNames.ToneClass(Tone) + (Alert != null ? " clash" : Note != null ? " note" : "");

    // Shorter blocks show less text (site.css). At WeekGrid's 1.1 px a minute, two lines need about 35 minutes and three
    // about 50: a "tiny" block shows the title only, a "short" one (e.g. 45 minutes) the title and the detail line
    // without the time (QA, B19), which stays in the hover text and for screen readers.
    public string SizeClass => (Ends - Starts).TotalMinutes switch
    {
        < 35 => " tiny", < 60 => " short", < 90 => " medium", < 120 => " compact", _ => "",
    };

    // Everything about the block, for its tooltip: the block itself may be too small to show it all.
    // The day in the page's language: shown on a page, never stored or sent (Greek step 3).
    public string Tooltip => $"{Title}, {DisplayNames.TimeRange(Day, Starts, Ends, System.Globalization.CultureInfo.CurrentCulture)}" +
        (Line2 != null ? $", {Line2}" : "") + (Line3 != null ? $", {Line3}" : "") +
        (Alert != null ? $". {Alert}" : "") + (Note != null ? $". {Note}" : "");
}

public class WeekGridModel
{
    public required IReadOnlyList<DayOfWeek> Days { get; init; }
    public required TimeOnly From { get; init; }
    public required TimeOnly To { get; init; }
    public required IReadOnlyList<WeekBlock> Blocks { get; init; }
    public required string Label { get; init; }
    // What an empty week says; null: the grid's own words in the page's language ("Week.Nothing").
    public string? EmptyText { get; set; }

    // A grid that fits every block, rounded out to whole hours, at least the given day.
    public static WeekGridModel Fit(IReadOnlyList<WeekBlock> blocks, IEnumerable<DayOfWeek> days, TimeOnly from, TimeOnly to, string label)
    {
        var allDays = days.Union(blocks.Select(b => b.Day)).OrderBy(d => d.WeekIndex()).ToList();
        TimeOnly first = blocks.Select(b => b.Starts).Append(from).Min();
        TimeOnly last = blocks.Select(b => b.Ends).Append(to).Max();
        return new WeekGridModel
        {
            Days = allDays.Count == 0 ? DisplayNames.Week[..5] : allDays,
            From = new TimeOnly(first.Hour, 0),
            To = last.Minute == 0 || last.Hour == 23 ? last : new TimeOnly(last.Hour + 1, 0),
            Blocks = blocks,
            Label = label,
        };
    }

    // Side-by-side columns for blocks that overlap on the same day: (lane, lanes in that day).
    public IReadOnlyList<(WeekBlock Block, int Lane, int Lanes)> Lanes()
    {
        var result = new List<(WeekBlock, int, int)>();
        foreach (var day in Blocks.GroupBy(b => b.Day))
        {
            // Lanes are counted per cluster of overlapping blocks, not per day: a class that overlaps nothing gets
            // the full width even if two other classes that day share theirs (QA, S7).
            var laneEnds = new List<TimeOnly>();
            var cluster = new List<(WeekBlock Block, int Lane)>();
            TimeOnly clusterEnds = TimeOnly.MinValue;

            void Flush()
            {
                result.AddRange(cluster.Select(p => (p.Block, p.Lane, laneEnds.Count)));
                cluster.Clear();
                laneEnds.Clear();
            }

            foreach (WeekBlock block in day.OrderBy(b => b.Starts).ThenBy(b => b.Ends))
            {
                if (cluster.Count > 0 && block.Starts >= clusterEnds)
                {
                    Flush();
                }

                int lane = laneEnds.FindIndex(end => end <= block.Starts);
                if (lane < 0)
                {
                    laneEnds.Add(block.Ends);
                    lane = laneEnds.Count - 1;
                }
                else
                {
                    laneEnds[lane] = block.Ends;
                }
                cluster.Add((block, lane));
                clusterEnds = cluster.Count == 1 || block.Ends > clusterEnds ? block.Ends : clusterEnds;
            }
            Flush();
        }
        return result;
    }
}

public class SessionFormViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseGroup))]
    [Display(Name = "Group")]
    [Choice]
    public int? GroupId { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseDay))]
    [Display(Name = "Day")]
    public DayOfWeek? Day { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterStartTime))]
    [Display(Name = "Starts at")]
    public TimeOnly? Starts { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseClassroom))]
    [Display(Name = "Classroom")]
    [Choice]
    public int? ClassroomId { get; set; }

    public SessionInput ToInput() => new(GroupId!.Value, ClassroomId!.Value, Day!.Value, Starts!.Value);
}

// The tabs of My schedule (the ?tab= value).
public static class ScheduleTabs
{
    public const string Week = "week";
    public const string Availability = "availability";
    public const string Book = "book";
    public const string CheckIns = "check-ins";
}

