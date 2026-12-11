namespace SecretariArt.Components.Layout;

// One administration section. Its Key is also its address: /admin/{organizationId}/{Key}. Label is the key of its
// name in Resources/SharedText (Admin.Section.…), as each group's name is (Admin.Group.…).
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
        ("Admin.Group.People", [
            new("members", "Admin.Section.Members"),
            new("enrolments", "Admin.Section.Enrolments"),
        ]),
        ("Admin.Group.SetUp", [
            new("rules", "Admin.Section.Rules"),
            new("classrooms", "Admin.Section.Classrooms"),
            new("courses", "Admin.Section.Courses"),
            new("bundles", "Admin.Section.Bundles"),
            new("settings", "Admin.Section.Settings"),
        ]),
        ("Admin.Group.Running", [
            new("schedule", "Admin.Section.Schedule"),
            new("payments", "Admin.Section.Payments"),
        ]),
    ];

    // The section with this key; Members for anything else.
    public static AdminSidebarLink Find(string? key) =>
        Groups.SelectMany(g => g.Links).FirstOrDefault(l => l.Key == key) ?? Groups[0].Links[0];
}
