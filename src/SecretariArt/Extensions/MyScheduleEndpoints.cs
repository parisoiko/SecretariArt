using System.Globalization;
using SecretariArt.Components.Pages;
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
                    ServiceResult result = read
                        ? await availability.AddAsync(request.HttpContext.User.UserId(), new AvailabilityInput(organizationId, day, from, to))
                        : ServiceResult.Fail("Choose the organisation and the day, and enter both times.");
                    if (result.Field != null)
                    {
                        // One field's (the end before the start): back to that organisation's form, under the field,
                        // with what was typed, as read (never the raw post) (milestone 8).
                        string formId = MySchedule.AvailabilityForm(organizationId);
                        flash.Refuse(request.HttpContext, new FieldRefusal(formId, result.Field, result.Error ?? "", new Dictionary<string, string>
                        {
                            ["Day"] = day.ToString(), ["From"] = from.ToString("HH:mm", CultureInfo.InvariantCulture),
                            ["To"] = to.ToString("HH:mm", CultureInfo.InvariantCulture),
                        }));
                        return Results.LocalRedirect($"/schedule?tab=availability#{formId}");
                    }
                    flash.Report(request.HttpContext, result);
                    return Results.LocalRedirect("/schedule?tab=availability");
                })
            .RequireAuthorization()
            .RequireAntiforgeryToken();
}
