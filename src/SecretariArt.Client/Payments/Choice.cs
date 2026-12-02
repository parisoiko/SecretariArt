namespace SecretariArt.Client.Payments;

// One option of a select, as the browser gets it: the value the form posts and the text shown. The server writes the
// labels (it knows CoursePricing.Display() and the discounts' names), so the island needs no server types.
public record Choice(string Value, string Label);
