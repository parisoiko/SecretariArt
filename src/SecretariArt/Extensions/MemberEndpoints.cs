using Microsoft.AspNetCore.Mvc;
using SecretariArt.Authorization;
using SecretariArt.Services;

namespace SecretariArt.Extensions;

public static class MemberEndpoints
{
    // Approving a join request. It has no page, and two pages post to it: Members, and Home's "Needs your attention",
    // which comes back to Home (?returnUrl=/). So it's an endpoint at the address the MVC action had, rather than a form
    // on one of the pages. Replaces AdministrationController.Approve.
    public static void MapMemberEndpoints(this WebApplication app) =>
        app.MapPost("/admin/{organizationId:int}/members/{membershipId:int}/approve",
                async (int organizationId, int membershipId, [FromQuery] string? returnUrl,
                       IMembershipService memberships, FlashMessageService flash, HttpContext context) =>
                {
                    // The policy has made sure there is a signed-in admin of this organisation.
                    flash.Report(context, await memberships.ApproveAsync(organizationId, membershipId, context.User.UserId()!));
                    return Results.LocalRedirect(LocalUrls.IsLocal(returnUrl) ? returnUrl! : $"/admin/{organizationId}/members");
                })
            // The same policy as the admin pages: it reads {organizationId} from this address.
            .RequireAuthorization(Policies.OrganizationAdmin)
            .RequireAntiforgeryToken()
            // Approving emails the person (email notifications step 7): counted with the other member changes.
            .RequireRateLimiting(RateLimitPolicies.MemberChanges);
}
