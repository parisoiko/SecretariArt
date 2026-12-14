using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SecretariArt.Resources;

namespace SecretariArt.Models;

// A sentence kept as its facts: a key of ScheduleText and its arguments, worded when it's shown, in the reader's
// language (Greek step 5). ScheduleChecker's problems and warnings are phrases, so one clash reads in Greek for one
// admin and in English for another; a draft's reasons for what it couldn't place are stored as phrases (DraftGap
// .Wording, JSON), because two admins of one school may read different languages (plan, default 9).
// The arguments are facts too: a typed name stays as typed, a day or a duration is worded in the reader's language, a
// count picks its form (Key.One / Key.Other), and a phrase can hold another ("For example: {1}").
public sealed record Phrase(string Key, IReadOnlyList<PhraseArg> Args)
{
    public static Phrase Of(string key, params PhraseArg[] args) => new(key, args);

    // Key.One or Key.Other by the count, which is {0}; the rest follow as {1}, {2}…
    public static Phrase Plural(string key, int count, params PhraseArg[] more) =>
        new(key + (count == 1 ? Client.Text.Plurals.One : Client.Text.Plurals.Other), [PhraseArg.Number(count), .. more]);

    // In the culture given; English without one (as DisplayNames: never the thread's by accident). Args can be missing
    // from stored JSON ({"Key":"Gap.NoRooms"}): none, then.
    public string Words(CultureInfo? culture = null)
    {
        CultureInfo c = culture ?? Languages.EnglishCulture;
        return ResourceText.Format<ScheduleText>(Key, c, (Args ?? []).Select(a => (object?)a.Words(c)).ToArray());
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    // Stored as JSON (DraftGap.Wording): {"Key":"Gap.NoRooms","Args":[]}.
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    // Null for what can't be read back as a phrase that words itself: not JSON, no key, a key ScheduleText doesn't
    // have, or arguments that don't fit it. The caller shows its own fallback instead of a key or an error page.
    public static Phrase? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        try
        {
            Phrase? phrase = JsonSerializer.Deserialize<Phrase>(json, Json);
            if (phrase == null || string.IsNullOrWhiteSpace(phrase.Key) ||
                ResourceText.Get<ScheduleText>(phrase.Key, Languages.EnglishCulture) == phrase.Key)
            {
                return null;
            }
            _ = phrase.Words();
            return phrase;
        }
        catch (Exception e) when (e is JsonException or FormatException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}

public enum PhraseArgKind { Text, Number, Word, Day, Minutes, Features, Group, When, Count, Names, Phrase }

// One argument of a phrase. Plain fields, so it stores as JSON as it is; the factories below say what each kind uses.
public sealed record PhraseArg(
    PhraseArgKind Kind, string? Text = null, string? Other = null, int? Value = null, IReadOnlyList<string?>? Items = null, Phrase? Inner = null)
{
    // Typed by someone (a room's, a course's, a person's name) or a time ("18:00"): the same in every language.
    public static PhraseArg Name(string? text) => new(PhraseArgKind.Text, Text: text ?? "");
    public static PhraseArg Time(TimeOnly time) => new(PhraseArgKind.Text, Text: time.ToString("HH:mm", CultureInfo.InvariantCulture));
    public static PhraseArg Number(int value) => new(PhraseArgKind.Number, Value: value);
    // A word of ScheduleText on its own ("a student").
    public static PhraseArg Word(string key) => new(PhraseArgKind.Word, Text: key);
    public static PhraseArg Day(DayOfWeek day) => new(PhraseArgKind.Day, Value: (int)day);
    public static PhraseArg Minutes(int minutes) => new(PhraseArgKind.Minutes, Value: minutes);
    // By name ("Mirrors, Piano"), as enums are stored everywhere: a stored phrase doesn't depend on the flags' numbers.
    public static PhraseArg Features(RoomFeatures features) => new(PhraseArgKind.Features, Text: features.ToString());
    // "Acting I (group A)" / "Acting I (τμήμα A)".
    public static PhraseArg Group(CourseGroup? group) => new(PhraseArgKind.Group, Text: group?.Course?.Name ?? "", Other: group?.Name ?? "");
    // "Tuesday 18:00–19:30".
    public static PhraseArg When(DayOfWeek day, TimeOnly starts, TimeOnly ends) =>
        new(PhraseArgKind.When, Text: starts.ToString("HH:mm", CultureInfo.InvariantCulture), Other: ends.ToString("HH:mm", CultureInfo.InvariantCulture), Value: (int)day);
    // "3 students" / "3 εγγραφές": ScheduleText Key.One / Key.Other with the count.
    public static PhraseArg Count(string key, int count) => new(PhraseArgKind.Count, Text: key, Value: count);
    // People's names in a sentence: "Anna", "Anna and Nikos", "Anna, Nikos and Eva", "Anna, Nikos and 3 others". A null
    // is someone without a name to show: "a student" / "ένα άτομο", in the reader's language.
    public static PhraseArg Names(IReadOnlyList<string?> names) =>
        new(PhraseArgKind.Names, Value: names.Count, Items: names.Count <= 3 ? names.ToList() : names.Take(2).ToList());
    public static PhraseArg Of(Phrase phrase) => new(PhraseArgKind.Phrase, Inner: phrase);

    public string Words(CultureInfo culture) => Kind switch
    {
        PhraseArgKind.Number => (Value ?? 0).ToString(culture),
        PhraseArgKind.Word => ResourceText.Get<ScheduleText>(Text ?? "", culture),
        PhraseArgKind.Day => ((DayOfWeek)(Value ?? 0)).Name(culture),
        PhraseArgKind.Minutes => DisplayNames.Minutes(Value ?? 0, culture),
        // "piano, mirrors" / "πιάνο, καθρέφτες".
        PhraseArgKind.Features => string.Join(", ", (Enum.TryParse(Text, out RoomFeatures features) ? features : RoomFeatures.None).Split()
            .Select(f => f.Display(culture).ToLower(culture))),
        PhraseArgKind.Group => ResourceText.Format<SharedText>("Group.Title", culture, Text, Other),
        PhraseArgKind.When => DisplayNames.TimeRange((DayOfWeek)(Value ?? 0), TimeOnly.ParseExact(Text!, "HH:mm", CultureInfo.InvariantCulture),
            TimeOnly.ParseExact(Other!, "HH:mm", CultureInfo.InvariantCulture), culture),
        PhraseArgKind.Count => ResourceText.Plural<ScheduleText>(Text ?? "", Value ?? 0, culture),
        PhraseArgKind.Names => NamesWords(culture),
        PhraseArgKind.Phrase => Inner?.Words(culture) ?? "",
        _ => Text ?? "",
    };

    private string NamesWords(CultureInfo culture)
    {
        var items = (Items ?? []).Select(i => i ?? ResourceText.Get<ScheduleText>("Check.AStudent", culture)).ToList();
        int total = Value ?? items.Count;
        return total <= 3 || items.Count < 2
            ? ResourceText.AndList(items, culture)
            : ResourceText.Format<ScheduleText>("Names.Others", culture, items[0], items[1], total - 2);
    }
}
