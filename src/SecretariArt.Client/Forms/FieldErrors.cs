namespace SecretariArt.Client.Forms;

// Reading the page's messages (by property name) inside an island, whose plain inputs have no InputBase to set
// aria-invalid for them.
public static class FieldErrors
{
    // "true" when the field has a message; null leaves the attribute out.
    public static string? Invalid(this IReadOnlyDictionary<string, string> errors, string field) =>
        errors.ContainsKey(field) ? "true" : null;

    public static string? Message(this IReadOnlyDictionary<string, string> errors, string field) =>
        errors.GetValueOrDefault(field);
}
