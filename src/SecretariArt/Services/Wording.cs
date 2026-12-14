using System.Globalization;

namespace SecretariArt.Services;

// What a bell notice says, in any language (Greek step 6, plan default 5): the caller gives the words as a function of
// the reader's culture, and NotificationService words each person's notice in their own language when it makes it,
// then stores the finished sentence (owner, Q4 A: a notice keeps the words it was written in, so nothing is stored to
// word it again later). Typed names stay as typed; dates, amounts and counts are formatted in that culture.
// The email made from the notice is worded in English until Greek step 7.
public sealed class Wording
{
    private readonly Func<CultureInfo, string> _words;

    private Wording(Func<CultureInfo, string> words) => _words = words;

    public static Wording Of(Func<CultureInfo, string> words) => new(words);

    // The same words in every language: only for text nobody needs to translate (a test's, or typed text alone).
    public static Wording Same(string text) => new(_ => text);

    public string In(CultureInfo culture) => _words(culture);
}
