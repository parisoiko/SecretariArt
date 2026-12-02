namespace SecretariArt.Client.Rules;

// What the Rules form holds, as the browser has it: the island's one parameter. It travels from the server page into
// the browser (serialised as JSON in the page), so it is plain data: day names, times and dates as the fields write
// them ("10:00", "2026-09-14"), numbers.
public class RulesState
{
    // "Monday", "Wednesday"…: the names the form posts as Input.Days.
    public List<string> Days { get; set; } = [];
    public string DayStarts { get; set; } = "";
    public string DayEnds { get; set; } = "";
    public int? SlotMinutes { get; set; }
    public int? MinSessionMinutes { get; set; }
    public int? MaxSessionMinutes { get; set; }
    public int? MinSessionsPerWeek { get; set; }
    public int? MaxSessionsPerWeek { get; set; }
    public int? BreakBetweenSessionsMinutes { get; set; }
    public int? MaxTeachingHoursPerDay { get; set; }
    public string TermStarts { get; set; } = "";
    public string TermEnds { get; set; } = "";
}
