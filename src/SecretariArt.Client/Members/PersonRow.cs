namespace SecretariArt.Client.Members;

// One person on the Members page, as the browser needs them: plain data, written by the server into the page.
// Roles are "Admin", "Teacher", "Student" (several when someone holds more than one here). Lang is the HTML lang
// of their name ("el" for a Greek name), worked out on the server. RemoveUrl: their remove page (B6), as a plain
// address the server builds; null when there's nothing to remove yet (an admin only, as admins can't be removed yet).
public record PersonRow(string Name, string? Lang, string Initials, string? Email, string? Phone, List<string> Roles, bool IsMe,
    string? RemoveUrl = null);
