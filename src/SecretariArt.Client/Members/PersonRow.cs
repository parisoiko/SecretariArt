namespace SecretariArt.Client.Members;

// One person on the Members page, as the browser needs them: plain data, written by the server into the page.
// Roles are "Admin", "Teacher", "Student" (several when someone holds more than one here). Lang is the HTML lang
// of their name ("el" for a Greek name), worked out on the server. RemoveUrl: their remove page (B6), as a plain
// address the server builds; null when there's nothing they can be removed as (the school's only admin, and nothing else).
// MakeAdminUrl: the page that makes them an admin too (B6 step 6); null for anyone who is one already. MadeAdmin: who
// made them an admin and when, when that was recorded. HistoryUrl: their history page here (membership history, step 4).
public record PersonRow(string Name, string? Lang, string Initials, string? Email, string? Phone, List<string> Roles, bool IsMe,
    string? RemoveUrl = null, string? MakeAdminUrl = null, MadeAdminNote? MadeAdmin = null, string? HistoryUrl = null);

// "Made admin by Eleni Papadopoulou on 7 Dec 2026". By: the admin's name, or null when it was the person viewing the
// page ("by you"); ByLang: the HTML lang of that name. On: the date in the school's time, already written out.
public record MadeAdminNote(string? By, string? ByLang, string On);
