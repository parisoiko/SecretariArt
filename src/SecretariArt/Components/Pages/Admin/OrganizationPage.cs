using Microsoft.AspNetCore.Components;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Components.Pages.Admin;

// The base of every page of one organisation's administration (@inherits OrganizationPage), as
// OrganizationAdminController was for the MVC tabs. Every such page's address starts /admin/{OrganizationId}/, and the
// folder's _Imports.razor puts the OrganizationAdmin policy on it: by the time a page runs, the signed-in person is an
// active admin of an active organisation with that id. This loads it once, then calls the page's own LoadAsync.
public abstract class OrganizationPage : ComponentBase
{
    // From the route: {OrganizationId:int}. The policy reads the same route value (Authorization/OrganizationAdminRequirement.cs).
    [Parameter] public int OrganizationId { get; set; }

    [Inject] private IOrganizationService Organizations { get; set; } = default!;

    // Null only during the first render (see notes, step 6), which never reaches the browser in static rendering.
    protected Organization? Organization { get; private set; }

    // True once LoadAsync has finished. Pages begin with `@if (!Loaded) { return; }`: the first render runs at the first
    // await, before loading ends, and on a post a page's posted model is already filled while the others aren't yet
    // (QA, B13: an EditForm with no model). On SQLite in the tests loading finishes first, so only LocalDB shows it.
    protected bool Loaded { get; private set; }

    // A new value for each request, as a WebAssembly island's @key. Enhanced navigation to the same page keeps an island
    // whose parameters haven't changed, and with it anything changed there but not saved. A new key makes the browser
    // start the island again from what the server has just rendered (step 21).
    protected string RenderKey { get; } = Guid.NewGuid().ToString("N");

    protected sealed override async Task OnInitializedAsync()
    {
        Organization = await Organizations.FindAsync(OrganizationId);
        await LoadAsync();
        Loaded = true;
    }

    // The page's own data, once Organization is set.
    protected virtual Task LoadAsync() => Task.CompletedTask;
}
