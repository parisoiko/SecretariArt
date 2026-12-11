using System.Globalization;

namespace SecretariArt.Models;

// The two languages the site speaks (Greek milestone): what an account stores (ApplicationUser.Language, "el" or "en")
// and the culture each one means. en-GB, not en-US: the British spelling and dates the site has always used.
public static class Languages
{
    public const string Greek = "el";
    public const string English = "en";

    public static readonly CultureInfo GreekCulture = CultureInfo.GetCultureInfo("el-GR");
    public static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-GB");

    public static bool IsKnown(string? language) => language is Greek or English;

    // The culture for a stored language; English for anything else (null: never chose).
    public static CultureInfo Culture(string? language) => language == Greek ? GreekCulture : EnglishCulture;

    // The language a culture speaks: Greek for el and el-GR, English for anything else.
    public static string Of(CultureInfo culture) =>
        culture.TwoLetterISOLanguageName == Greek ? Greek : English;
}
