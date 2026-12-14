using System.Globalization;
using SecretariArt.Models;

namespace SecretariArt.Extensions;

// Amounts and percentages as people type them: "12.50", "12,50" (the Greek way), "€ 1250" or "1250". A comma is read
// as the decimal point, never as a thousands separator, so "12,50" can't silently become €1,250 (QA, P4). Anything
// else ambiguous ("1.250,00", "1,2,3") is refused with a message instead of being guessed.
// Blazor forms keep money fields as the text that was typed and read them with this, so a refused form shows back
// exactly what was typed.
public static class MoneyText
{
    // The longest amount read, spaces and € left out ("100000.00" is 9).
    public const int MaxLength = 20;

    // True with the amount, or with null when nothing was typed. False when it isn't an amount; `unclear` then says
    // why when there's something specific to say ("“1.250” could mean 1250 or 1.25…"), or is null.
    public static bool TryParse(string? typed, out decimal? value, out string? unclear)
    {
        (value, unclear) = (null, null);
        string text = (typed ?? "").Replace("€", "").Replace((char)0xA0, ' ').Replace(" ", "").Trim();
        if (text.Length == 0)
        {
            return true;
        }
        // No amount is this long; refusing it plainly also keeps the message below from echoing a page of text.
        if (text.Length > MaxLength)
        {
            return false;
        }

        // "1.250" or "1,250": thousands the Greek or the English way, or one and a quarter? Ask rather than guess (QA, P12).
        int separator = text.IndexOfAny(['.', ',']);
        if (separator > 0 && text.Length - separator - 1 == 3 && text.Count(c => c is '.' or ',') == 1 && text[(separator + 1)..].All(char.IsDigit))
        {
            string whole = text[..separator] + text[(separator + 1)..];
            // As typed ("€ 1.250"), unless padded out with spaces: then without them, so the echo stays short.
            string shown = typed!.Trim() is var trimmed && trimmed.Length <= 2 * MaxLength ? trimmed : text;
            // In the page's language, with its decimal mark: "1,25" in Greek, "1.25" in English (Greek step 5).
            string small = text[..separator] + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + text[(separator + 1)..(separator + 3)];
            unclear = Resources.ResourceText.Format<Resources.ValidationText>("MoneyUnclear", null, shown, whole, small);
            return false;
        }

        if (text.Count(c => c is ',' or '.') <= 1 &&
            decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal parsed))
        {
            value = parsed;
            return true;
        }
        return false;
    }

    // How an amount is shown back in a form field: "12.50", or "12.5" for a percentage; with the page's decimal mark
    // ("12,50" on a Greek page, QA L9), which TryParse reads either way. Never a thousands separator (the format has
    // none). Without a culture, British English (DisplayNames' rule), never the thread's.
    public static string Field(decimal? amount, string format = "0.00####", CultureInfo? culture = null) =>
        amount?.ToString(format, culture ?? Languages.EnglishCulture) ?? "";
}
