using System.Globalization;
using SecretariArt.Resources;

namespace SecretariArt.Models;

// What a charge is for, in the reader's language (Greek milestone, default 8). Billing stores what a charge is (its
// kind, the course's or bundle's name as billed, the month, the classes and their price) and the words are made here
// each time it's shown: Giorgos reads "Acting I, Δεκέμβριος 2026" and Eleni "Acting I, December 2026" for the same
// charge. A one-off charge is what the admin typed, the same in every language; so is an automatic charge from before
// this step whose stored English couldn't be read back (ItemName null, ChargeItemName migration).
// Without a culture, British English, never the thread's (DisplayNames' rule): emails that quote a charge stay
// English until Greek step 7; bell notices pass their reader's culture (step 6).
public static class ChargeText
{
    // "Acting I, December 2026"; "Year 1 – Acting (bundle), December 2026"; "Contemporary, November 2026: 4 classes ×
    // €12.00". The same words billing stored before this step, so old and new charges read alike in English.
    public static string Describe(this Charge charge, CultureInfo? culture = null)
    {
        if (charge.ItemName is not string name || charge.Month is not DateOnly month || charge.Kind == ChargeKind.Other)
        {
            return charge.Description;
        }
        CultureInfo c = culture ?? Languages.EnglishCulture;
        string monthName = DisplayNames.MonthName(month, c);
        return charge.Kind switch
        {
            ChargeKind.Bundle => ResourceText.Format<PaymentsText>("Charge.Bundle", c, name, monthName),
            ChargeKind.PerClass when charge.Classes is int classes and > 0 => ResourceText.Format<PaymentsText>("Charge.PerClass", c,
                name, monthName, ResourceText.Plural<PaymentsText>("Charge.Classes", classes, c),
                // The price of one class: what was billed for each (billing multiplies the course's price by the count).
                DisplayNames.Money(charge.BaseAmount / classes, c)),
            _ => ResourceText.Format<PaymentsText>("Charge.Monthly", c, name, monthName),
        };
    }
}
