namespace SecretariArt.Client.Members;

// One person on the Members page, as the browser needs them: plain data, written by the server into the page.
// Roles are "Admin", "Teacher", "Student" (several when someone holds more than one here). Lang is the HTML lang
// of their name ("el" for a Greek name), worked out on the server.
public record PersonRow(string Name, string? Lang, string Initials, string? Email, string? Phone, List<string> Roles, bool IsMe);
