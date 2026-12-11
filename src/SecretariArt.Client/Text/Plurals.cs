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
}
