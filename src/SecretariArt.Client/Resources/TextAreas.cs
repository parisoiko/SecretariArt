namespace SecretariArt.Client.Resources;

// The islands' own words, one pair of .resx files per island folder (MembersText.resx and MembersText.el.resx…), as in
// the server project's Resources/. The browser loads the Greek ones (a satellite assembly) when the page is Greek:
// site.js starts Blazor with the page's culture.

// Members: the copy-link button, the people table.
public sealed class MembersText;

// Rules: the fields and their summary.
public sealed class RulesText;

// Payments: prices, discounts, no-shows.
public sealed class PaymentsText;

// Courses: the student picker.
public sealed class CoursesText;

// Forms: field errors and the form alert.
public sealed class FormsText;
