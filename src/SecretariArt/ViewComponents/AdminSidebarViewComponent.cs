using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;

namespace SecretariArt.ViewComponents;

// One administration section. Its Key is also its address: /admin/{organizationId}/{Key}. Links are written as
// addresses, not controller and action names, because the sections move to Blazor one by one and MVC can only name
// its own controllers (a missing one renders an empty href).
public record AdminSidebarLink(string Key, string Label, int Badge = 0)
{
    public string Href(int organizationId) => $"/admin/{organizationId}/{Key}";
}

public record AdminSidebarModel(Organization Organization, string Active, IReadOnlyList<(string Group, IReadOnlyList<AdminSidebarLink> Links)> Groups);

// The administration sections of one organisation, grouped the way the work goes: people, setting up, running it.
// MVC views name their section with ViewData["AdminTab"]; Blazor pages are matched by address.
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

// The MVC admin pages' sidebar (Components/Layout/AdminSidebar.razor is the Blazor one). Members carries the number of
// people waiting for approval, so it's seen from every admin page.
public class AdminSidebarViewComponent(SecretariArtDbContext db) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(Organization organization, string active)
    {
        int waiting = await db.Memberships.CountAsync(m => m.OrganizationId == organization.Id && m.Status == MembershipStatus.Pending);
        var groups = AdminSections.Groups
            .Select(g => (g.Group, (IReadOnlyList<AdminSidebarLink>)g.Links.Select(l => l.Key == "members" ? l with { Badge = waiting } : l).ToList()))
            .ToList();
        return View(new AdminSidebarModel(organization, active, groups));
    }
}
