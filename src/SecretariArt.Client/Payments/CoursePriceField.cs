namespace SecretariArt.Client.Payments;

// One course's row on Prices, as the browser has it. Pricing is the CoursePricing name ("NotSet", "Monthly",
// "PerClass") that the form posts; Price is the amount as typed (read with MoneyText on the server). Settable, because
// the island binds the fields to it. Lang is the HTML lang of the name, worked out on the server. Error is what's wrong
// with the price after a refused save, shown under its box (milestone 8).
public class CoursePriceField
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Lang { get; set; }
    public string Pricing { get; set; } = PriceUnit.NotSet;
    public string? Price { get; set; }
    public string? Error { get; set; }

    // A way to pay the server couldn't read (only a crafted post sends one), shown under the select.
    public string? PricingError { get; set; }
}
