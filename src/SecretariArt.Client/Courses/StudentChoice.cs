namespace SecretariArt.Client.Courses;

// A student who could be added to a group: plain data for the browser (Lang is the HTML lang of the name).
public record StudentChoice(string Id, string Name, string? Lang);
