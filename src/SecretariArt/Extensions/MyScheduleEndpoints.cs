using System.Globalization;
using SecretariArt.Services;

namespace SecretariArt.Extensions;

public static class MyScheduleEndpoints
{
    // A teacher's "Add" on the Availability tab of My schedule: one small form per organisation, each with its own
    // day and times, posting here, at the address the MVC action had. (One form of the page would post every
    // organisation's fields at once; a form name per organisation would fail for one the teacher has just left.)
    // Replaces MyScheduleController.AddAvailability. Any signed-in person may post; the service only saves times where
    // they're an approved teacher.
    public static void MapMyScheduleEndpoints(this WebApplication app) =>
        app.MapPost("/schedule/availability",
                async (HttpRequest request, IAvailabilityService availability, FlashMessageService flash) =>
                {
                    IFormCollection form = await request.ReadFormAsync();
                    bool read = int.TryParse(form["OrganizationId"], out int organizationId)
                        & Enum.TryParse(form["Day"], out DayOfWeek day) & Enum.IsDefined(day)
                        & TimeOnly.TryParse(form["From"], CultureInfo.InvariantCulture, out TimeOnly from)
                        & TimeOnly.TryParse(form["To"], CultureInfo.InvariantCulture, out TimeOnly to);
                    flash.Report(request.HttpContext, read
                        ? await availability.AddAsync(request.HttpContext.User.UserId(), new AvailabilityInput(organizationId, day, from, to))
                        : ServiceResult.Fail("Choose the organisation and the day, and enter both times."));
                    return Results.LocalRedirect("/schedule?tab=availability");
                })
            .RequireAuthorization()
            .RequireAntiforgeryToken();
}
