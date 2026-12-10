namespace SecretariArt.Components.Layout;

// One administration section. Its Key is also its address: /admin/{organizationId}/{Key}.
public record AdminSidebarLink(string Key, string Label, int Badge = 0)
{
    public string Href(int organizationId) => $"/admin/{organizationId}/{Key}";
}

// The administration sections of one organisation, grouped the way the work goes: people, setting up, running it.
// AdminSidebar.razor draws them, OrgSwitcher.razor keeps the section when changing organisation, and pages are
// matched to their section by address. (Was in ViewComponents/AdminSidebarViewComponent.cs with the MVC sidebar.)
public static class AdminSections
{
    public static readonly IReadOnlyList<(string Group, IReadOnlyList<AdminSidebarLink> Links)> Groups =
    [
        ("People", [
            new("members", "Members"),
            new("enrolments", "Enrolments"),
        ]),
        ("Set-up", [
            new("rules", "Rules"),
            new("classrooms", "Classrooms"),
            new("courses", "Courses"),
            new("bundles", "Bundles"),
            new("settings", "Settings"),
        ]),
        ("Running", [
            new("schedule", "Schedule"),
            new("payments", "Payments"),
        ]),
    ];

    // The section with this key; Members for anything else.
    public static AdminSidebarLink Find(string? key) =>
        Groups.SelectMany(g => g.Links).FirstOrDefault(l => l.Key == key) ?? Groups[0].Links[0];
}
