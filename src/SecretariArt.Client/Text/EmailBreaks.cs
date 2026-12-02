namespace SecretariArt.Client.Text;

public static class EmailBreaks
{
    // An email address in the pieces between which a line may break: before "@" and before each ".", rather than
    // mid-word, for narrow phone cards (QA N1). "puppets@ioannina.app" → "puppets", "@ioannina", ".app".
    // <EmailText Value="…" /> (Components/Shared/EmailText.razor) puts a <wbr /> between them.
    public static IReadOnlyList<string> BreakPoints(string? email)
    {
        if (string.IsNullOrEmpty(email))
        {
            return [];
        }

        var parts = new List<string>();
        int start = 0;
        for (int i = 1; i < email.Length; i++)
        {
            if (email[i] is '@' or '.')
            {
                parts.Add(email[start..i]);
                start = i;
            }
        }
        parts.Add(email[start..]);
        return parts;
    }
}
