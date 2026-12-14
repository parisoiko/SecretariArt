using Microsoft.Extensions.Localization;
using SecretariArt.Authorization;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Services;

namespace SecretariArt.Extensions;

public static class CourseEndpoints
{
    // "Add students" on a course's page: each group has its own form with its own checkboxes, posting here, at the
    // address the MVC action had. Why not a form of the page: one shared form would mix the ticks of every group, and a
    // form per group would need a name per group, so a post for a group deleted in the meantime would find no form of
    // that name and fail with an error page. Here it gets "couldn't find". Replaces CoursesController.AddStudents.
    public static void MapCourseEndpoints(this WebApplication app) =>
        app.MapPost("/admin/{organizationId:int}/courses/groups/{groupId:int}/students",
                async (int organizationId, int groupId, HttpRequest request,
                       ICourseService courses, IEnrolmentService enrolments, FlashMessageService flash, IStringLocalizer<AdminText> T) =>
                {
                    CourseGroup? group = await courses.FindGroupAsync(organizationId, groupId);
                    if (group == null)
                    {
                        flash.Problem(request.HttpContext, T["Group.NotFound"]);
                        return Results.LocalRedirect($"/admin/{organizationId}/courses");
                    }

                    // One StudentIds value per ticked box; none ticked, and the service says "Tick the students to add."
                    List<string> studentIds = (await request.ReadFormAsync())["StudentIds"]
                        .Where(id => !string.IsNullOrEmpty(id)).Select(id => id!).ToList();
                    flash.Report(request.HttpContext, await enrolments.EnrolManyAsync(organizationId, groupId, studentIds));
                    return Results.LocalRedirect($"/admin/{organizationId}/courses/{group.CourseId}#group-{groupId}");
                })
            // The policy reads {organizationId} from this address, as for the admin pages.
            .RequireAuthorization(Policies.OrganizationAdmin)
            .RequireAntiforgeryToken();
}
