using System.Globalization;
using System.Text;

namespace SecretariArt.Services;

// A small iCalendar (RFC 5545) writer for the calendar export (calendar milestone, plan default 6): only what we write,
// a handful of properties and one fixed time zone. Not Ical.Net: that's mostly a parser and recurrence engine we'd
// never use, and one more package to watch for advisories (the tests use it to read what this writes).
//
// What RFC 5545 asks of a writer, and this does:
// - text values escaped: backslash, semicolon, comma and new lines (\\ \; \, \n); other control characters, invisible
//   format characters and Unicode line separators dropped;
// - lines folded at 75 octets (UTF-8 bytes, not characters), continued on the next line after one space, and never in
//   the middle of a letter (a Greek letter is two bytes, an emoji four);
// - CRLF at the end of every line, the last one included.
public sealed class ICalWriter
{
    // Octets per line, not counting the line break (RFC 5545 3.1). A continuation line's leading space counts.
    public const int LineOctets = 75;

    public const string AthensZone = "Europe/Athens";

    private readonly StringBuilder _text = new();

    // A property whose value is already in iCalendar form (dates, numbers, a recurrence rule): written as given.
    public ICalWriter Property(string name, string value)
    {
        foreach (string line in Fold($"{name}:{value}"))
        {
            _text.Append(line).Append("\r\n");
        }
        return this;
    }

    // A text property (SUMMARY, LOCATION, DESCRIPTION…): escaped first, because what a school typed can hold anything.
    public ICalWriter Text(string name, string value) => Property(name, Escape(value));

    public ICalWriter Begin(string component) => Property("BEGIN", component);

    public ICalWriter End(string component) => Property("END", component);

    // Europe/Athens as calendar apps need it, so a class keeps its hour across the clock changes wherever the phone is:
    // EET (+02:00) in winter, EEST (+03:00) from the last Sunday of March (03:00 local) to the last Sunday of October
    // (04:00 local), the EU rule since 1996.
    public ICalWriter AthensTimeZone() =>
        Begin("VTIMEZONE")
            .Property("TZID", AthensZone)
            .Begin("DAYLIGHT")
            .Property("TZOFFSETFROM", "+0200").Property("TZOFFSETTO", "+0300").Property("TZNAME", "EEST")
            .Property("DTSTART", "19700329T030000").Property("RRULE", "FREQ=YEARLY;BYMONTH=3;BYDAY=-1SU")
            .End("DAYLIGHT")
            .Begin("STANDARD")
            .Property("TZOFFSETFROM", "+0300").Property("TZOFFSETTO", "+0200").Property("TZNAME", "EET")
            .Property("DTSTART", "19701025T040000").Property("RRULE", "FREQ=YEARLY;BYMONTH=10;BYDAY=-1SU")
            .End("STANDARD")
            .End("VTIMEZONE");

    public override string ToString() => _text.ToString();

    // RFC 5545 3.3.11: \ ; , escaped, a new line as \n (whatever the line ending typed), and the other control
    // characters dropped: they aren't allowed in a TEXT value, and a calendar app may refuse the whole file over one.
    public static string Escape(string? text)
    {
        var escaped = new StringBuilder();
        string value = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\': escaped.Append(@"\\"); break;
                case ';': escaped.Append(@"\;"); break;
                case ',': escaped.Append(@"\,"); break;
                case '\n': escaped.Append(@"\n"); break;
                case '\t': escaped.Append(' '); break;
                default:
                    if (!char.IsControl(c) && !Invisible(c))
                    {
                        escaped.Append(c);
                    }
                    break;
            }
        }
        return escaped.ToString();
    }

    // Invisible format characters (U+202E right-to-left override, U+200B zero-width space…) and the Unicode line and
    // paragraph separators (U+2028, U+2029): a typed name could use them to look like something else in a calendar
    // app, or to break a line where the reader doesn't expect one.
    private static bool Invisible(char c) =>
        CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    // One content line as folded lines (RFC 5545 3.1): at most 75 octets each, the next ones starting with a space.
    // Splits only between whole characters (runes), so a Greek letter or an emoji is never cut in two.
    public static IEnumerable<string> Fold(string line)
    {
        var current = new StringBuilder();
        int octets = 0;
        foreach (Rune rune in line.EnumerateRunes())
        {
            int size = rune.Utf8SequenceLength;
            if (octets + size > LineOctets)
            {
                yield return current.ToString();
                current.Clear().Append(' ');
                octets = 1;
            }
            current.Append(rune.ToString());
            octets += size;
        }
        yield return current.ToString();
    }

    // A wall-clock time at the school, for DTSTART;TZID=Europe/Athens.
    public static string Local(DateTime time) => time.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);

    // A moment in UTC, for DTSTAMP, LAST-MODIFIED and a recurrence's UNTIL (RFC 5545 3.3.10: UTC when DTSTART has a zone).
    public static string Utc(DateTime utc) => utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
}
