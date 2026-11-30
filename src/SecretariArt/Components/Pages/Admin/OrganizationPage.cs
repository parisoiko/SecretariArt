using Microsoft.AspNetCore.Components;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Components.Pages.Admin;

// The base of every page of one organisation's administration (@inherits OrganizationPage), as
// OrganizationAdminController is for the MVC tabs. Every such page's address starts /admin/{OrganizationId}/, and the
// folder's _Imports.razor puts the OrganizationAdmin policy on it: by the time a page runs, the signed-in person is an
// active admin of an active organisation with that id. This loads it once, then calls the page's own LoadAsync.
public abstract class OrganizationPage : ComponentBase
{
    // From the route: {OrganizationId:int}. The policy reads the same route value (Authorization/OrganizationAdminRequirement.cs).
    [Parameter] public int OrganizationId { get; set; }

    [Inject] private IOrganizationService Organizations { get; set; } = default!;

    // Null only during the first render (see notes, step 6), which never reaches the browser in static rendering.
    protected Organization? Organization { get; private set; }

    protected sealed override async Task OnInitializedAsync()
    {
        Organization = await Organizations.FindAsync(OrganizationId);
        await LoadAsync();
    }

    // The page's own data, once Organization is set.
    protected virtual Task LoadAsync() => Task.CompletedTask;
}
