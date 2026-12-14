using SecretariArt.Models;

namespace SecretariArt.Tests;

// ScheduleChecker's problems and warnings, and a draft's reasons, are phrases (Greek step 5): tests read them in
// English, as the pages of an English-speaking admin show them.
internal static class PhraseWords
{
    public static List<string> Words(this IEnumerable<Phrase> phrases) => phrases.Select(p => p.Words()).ToList();
}
