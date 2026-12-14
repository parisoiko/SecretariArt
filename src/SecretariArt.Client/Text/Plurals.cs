using Microsoft.Extensions.Localization;

namespace SecretariArt.Client.Text;

// Counts in words. Greek, like English, has two forms, one and more ("1 νέα", "3 νέες"; "1 new", "3 new"), so a counted
// phrase is two keys, Key.One and Key.Other, each with the count as {0} (plan, default 6). GreekResourcesTests checks
// that every .One has its .Other.
public static class Plurals
{
    public const string One = ".One", Other = ".Other";

    public static LocalizedString Plural(this IStringLocalizer localizer, string key, int count) =>
        localizer[key + (count == 1 ? One : Other), count];

    // The same with more to fill in after the count: {0} is the count, {1}… the rest ("{1}, {0} classes a week").
    public static LocalizedString Plural(this IStringLocalizer localizer, string key, int count, params object?[] more) =>
        // string.Format writes a null as nothing; the indexer takes no nulls.
        localizer[key + (count == 1 ? One : Other), [count, .. more.Select(m => m ?? "")]];
}
