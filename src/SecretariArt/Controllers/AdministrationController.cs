using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecretariArt.Authorization;
using SecretariArt.Extensions;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Controllers;

// The Members page's actions: approve, reject, a new invite code. The page itself (and /admin) are Blazor now
// (Components/Pages/Admin/Members.razor, Components/Pages/AdminIndex.razor); these actions move in step 9b.
[Route("admin")]
public class AdministrationController(IOrganizationService organizations, IMembershipService memberships) : Controller
{
    [Authorize(Policy = Policies.OrganizationAdmin)]
    [HttpPost("{organizationId:int}/members/{membershipId:int}/approve")]
    public async Task<IActionResult> Approve([FromRoute] int organizationId, [FromRoute] int membershipId, string? returnUrl = null)
    {
        this.Report(await memberships.ApproveAsync(organizationId, membershipId));
        // Approving from the Home page ("Needs your attention") goes back there.
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : Redirect(MembersUrl(organizationId));
    }

    // Rejecting has its own page: the admin must give a reason, which the person then sees on their Home page.
    [Authorize(Policy = Policies.OrganizationAdmin)]
    [HttpGet("{organizationId:int}/members/{membershipId:int}/reject")]
    public async Task<IActionResult> Reject([FromRoute] int organizationId, [FromRoute] int membershipId)
    {
        Membership? request = await memberships.FindPendingAsync(organizationId, membershipId);
        return request == null ? RequestGone(organizationId) : View("Reject", Describe(request, new RejectViewModel()));
    }

    [Authorize(Policy = Policies.OrganizationAdmin)]
    [HttpPost("{organizationId:int}/members/{membershipId:int}/reject")]
    public async Task<IActionResult> Reject([FromRoute] int organizationId, [FromRoute] int membershipId, RejectViewModel model)
    {
        if (!ModelState.IsValid)
        {
            Membership? request = await memberships.FindPendingAsync(organizationId, membershipId);
            return request == null ? RequestGone(organizationId) : View("Reject", Describe(request, model));
        }

        this.Report(await memberships.RejectAsync(organizationId, membershipId, model.Reason));
        return Redirect(MembersUrl(organizationId));
    }

    [Authorize(Policy = Policies.OrganizationAdmin)]
    [HttpPost("{organizationId:int}/invite-code")]
    public async Task<IActionResult> RegenerateInviteCode([FromRoute] int organizationId)
    {
        string code = await organizations.RegenerateInviteCodeAsync(organizationId);
        TempData["Message"] = $"New invite code: {code}. The old code and link no longer work.";
        return Redirect(MembersUrl(organizationId));
    }

    private RejectViewModel Describe(Membership request, RejectViewModel model)
    {
        string role = request.Role.LowerName();
        model.Heading = $"Reject {request.User!.FullName}'s request";
        model.Details = $"{request.User.FullName} ({request.User.Email}) asked to join as a {role}. " +
                        $"They'll see your reason and can ask again after {RejectionReasons.RejoinWait.TotalMinutes:0} minutes.";
        model.CancelUrl = MembersUrl(request.OrganizationId);
        return model;
    }

    // The Members page is a Blazor page now: MVC can't name it with RedirectToAction or Url.Action.
    private static string MembersUrl(int organizationId) => $"/admin/{organizationId}/members";

    private IActionResult RequestGone(int organizationId)
    {
        this.Report(ServiceResult.Fail("We couldn't find that request, or it has already been handled."));
        return Redirect(MembersUrl(organizationId));
    }
}
