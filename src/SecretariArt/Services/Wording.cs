using System.Globalization;

namespace SecretariArt.Services;

// What a bell notice says, in any language (Greek step 6, plan default 5): the caller gives the words as a function of
// the reader's culture, and NotificationService words each person's notice in their own language when it makes it,
// then stores the finished sentence (owner, Q4 A: a notice keeps the words it was written in, so nothing is stored to
// word it again later). Typed names stay as typed; dates, amounts and counts are formatted in that culture.
// The email made from the notice is worded in the same language (Greek step 7), from the same words unless the caller
// gives the email its own: a bell that points at a page ("It's in your Schedule.") has an email form without the
// pointer, because the email's button says it instead.
public sealed class Wording
{
    private readonly Func<CultureInfo, string> _words;
    private readonly Func<CultureInfo, string>? _email;

    private Wording(Func<CultureInfo, string> words, Func<CultureInfo, string>? email)
    {
        _words = words;
        _email = email;
    }

    public static Wording Of(Func<CultureInfo, string> words) => new(words, null);

    // The bell's words and the email's, when they differ.
    public static Wording Of(Func<CultureInfo, string> words, Func<CultureInfo, string> email) => new(words, email);

    // Words that quote someone's own text («…», "…"), such as a turned-down request's reason (QA L10): when the bell's
    // notice would be too long, the quote is cut at a word with "…" and still closed; the email quotes it whole.
    // words: the sentence with the quoted text put in.
    public static Wording Quoting(Func<CultureInfo, string, string> words, string quoted, int limit = Models.TextLimits.Long) =>
        new(c =>
        {
            string whole = words(c, quoted);
            if (whole.Length <= limit)
            {
                return whole;
            }
            int room = limit - words(c, "").Length;
            return words(c, Models.DisplayNames.CutAtWord(quoted, Math.Max(room, 2)));
        }, c => words(c, quoted));

    // The same words in every language: only for text nobody needs to translate (a test's, or typed text alone).
    public static Wording Same(string text) => new(_ => text, null);

    public string In(CultureInfo culture) => _words(culture);

    // The email's sentence: its own words if it has them, else the bell's.
    public string InEmail(CultureInfo culture) => (_email ?? _words)(culture);
}
