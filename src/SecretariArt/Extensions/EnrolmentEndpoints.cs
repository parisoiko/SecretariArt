using Microsoft.AspNetCore.Mvc;
using SecretariArt.Authorization;
using SecretariArt.Services;

namespace SecretariArt.Extensions;

public static class EnrolmentEndpoints
{
    // Taking a student off a course. Two pages post here, a student's enrolments and a course's page, and each comes
    // back to itself through returnUrl (the course page to the group, #group-12). So it's an endpoint at the address
    // the MVC action had, like approve (MemberEndpoints). Replaces EnrolmentsController.Unenrol.
    public static void MapEnrolmentEndpoints(this WebApplication app) =>
        app.MapPost("/admin/{organizationId:int}/enrolments/{enrolmentId:int}/remove",
                async (int organizationId, int enrolmentId, [FromQuery] string? returnUrl,
                       IEnrolmentService enrolments, FlashMessageService flash, HttpContext context) =>
                {
                    flash.Report(context, await enrolments.UnenrolAsync(organizationId, enrolmentId));
                    return Results.LocalRedirect(LocalUrls.IsLocal(returnUrl) ? returnUrl! : $"/admin/{organizationId}/enrolments");
                })
            // The policy reads {organizationId} from this address, as for the admin pages.
            .RequireAuthorization(Policies.OrganizationAdmin)
            // Unenrolling cancels the student's upcoming check-ins and tells them (bell and email).
            .RequireRateLimiting(RateLimitPolicies.NotifyingChanges)
            .RequireAntiforgeryToken();
}
