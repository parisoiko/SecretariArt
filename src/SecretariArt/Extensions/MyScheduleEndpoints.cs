using System.Globalization;
using System.Text;
using Microsoft.Extensions.Localization;
using SecretariArt.Components.Pages;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Extensions;

public static class MyScheduleEndpoints
{
    // A teacher's "Add" on the Availability tab of My schedule: one small form per organisation, each with its own
    // day and times, posting here, at the address the MVC action had. (One form of the page would post every
    // organisation's fields at once; a form name per organisation would fail for one the teacher has just left.)
    // Replaces MyScheduleController.AddAvailability. Any signed-in person may post; the service only saves times where
    // they're an approved teacher.
    public static void MapMyScheduleEndpoints(this WebApplication app)
    {
        MapAvailability(app);
        MapCalendarDownload(app);
    }

    // Calendar milestone, step 1: "Download for your calendar" on My schedule. The signed-in person's own classes as an
    // .ics file to import, a snapshot that doesn't follow later changes (the page says so). It reads only the person
    // signed in, from their own session, so it takes nothing from the address. Not cached anywhere: it's someone's
    // timetable, and a shared computer's browser shouldn't keep it.
    public const string CalendarPath = "/schedule/calendar.ics";

    private static void MapCalendarDownload(WebApplication app) =>
        app.MapGet(CalendarPath, async (HttpContext http, ICalendarService calendars) =>
                {
                    HttpRequest request = http.Request;
                    string file = await calendars.BuildAsync(http.User.UserId(), $"{request.Scheme}://{request.Host}{request.PathBase}/");
                    http.Response.Headers.CacheControl = "no-store";
                    // UTF-8 without a byte-order mark: some calendar apps show one as a stray character.
                    return Results.File(new UTF8Encoding(false).GetBytes(file), "text/calendar; charset=utf-8", "secretariart-classes.ics");
                })
            .RequireAuthorization();

    private static void MapAvailability(WebApplication app) =>
        app.MapPost("/schedule/availability",
                async (HttpRequest request, IAvailabilityService availability, IMembershipService memberships, FlashMessageService flash,
                    IStringLocalizer<ScheduleText> T) =>
                {
                    IFormCollection form = await request.ReadFormAsync();
                    string userId = request.HttpContext.User.UserId();
                    // A refusal under a field needs that organisation's form on the page, which only its approved
                    // teachers have. Anything else (only a crafted post) gets the message at the top, where it shows.
                    if (!int.TryParse(form["OrganizationId"], out int organizationId))
                    {
                        flash.Report(request.HttpContext, ServiceResult.Fail(T["Availability.Incomplete"]));
                        return Results.LocalRedirect("/schedule?tab=availability");
                    }
                    if (!await memberships.HasActiveRoleAsync(userId, organizationId, MembershipRole.Teacher))
                    {
                        flash.Report(request.HttpContext, ServiceResult.Fail(T[AvailabilityService.NotATeacher]));
                        return Results.LocalRedirect("/schedule?tab=availability");
                    }

                    bool dayRead = Enum.TryParse(form["Day"], out DayOfWeek day) && Enum.IsDefined(day);
                    TimeOnly? from = ReadTime(form["From"]);
                    TimeOnly? to = ReadTime(form["To"]);

                    // A day or time missing or unreadable (only when the browser's checks are bypassed): every one
                    // under its own field at once, as the end before the start is, not a flash at the top (QA, W5).
                    var problems = new Dictionary<string, string>();
                    if (!dayRead)
                    {
                        problems[nameof(AvailabilityInput.Day)] = T["Availability.ChooseDay"];
                    }
                    if (from == null)
                    {
                        problems[nameof(AvailabilityInput.From)] = TimeProblem(form["From"], T["Availability.EnterStart"]);
                    }
                    if (to == null)
                    {
                        problems[nameof(AvailabilityInput.To)] = TimeProblem(form["To"], T["Availability.EnterEnd"]);
                    }
                    if (problems.Count == 0)
                    {
                        ServiceResult result = await availability.AddAsync(userId, new AvailabilityInput(organizationId, day, from!.Value, to!.Value));
                        if (result.Field == null)
                        {
                            flash.Report(request.HttpContext, result);
                            return Results.LocalRedirect("/schedule?tab=availability");
                        }
                        problems[result.Field] = result.Error ?? "";
                    }

                    // Back to that organisation's form, each message under its field (the first one named, where the
                    // cursor goes), with each field's value as read (never the raw post): one that couldn't be read
                    // comes back empty, and a day that isn't one leaves the form's own default (milestone 8).
                    string formId = MySchedule.AvailabilityForm(organizationId);
                    var typed = new Dictionary<string, string>
                    {
                        ["From"] = from?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "",
                        ["To"] = to?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "",
                    };
                    if (dayRead)
                    {
                        typed["Day"] = day.ToString();
                    }
                    var (field, message) = problems.First();
                    flash.Refuse(request.HttpContext, new FieldRefusal(formId, field, message, typed)
                    {
                        Others = problems.Skip(1).ToDictionary(p => p.Key, p => p.Value),
                    });
                    return Results.LocalRedirect($"/schedule?tab=availability#{formId}");
                })
            .RequireAuthorization()
            .RequireAntiforgeryToken();

    private static TimeOnly? ReadTime(string? posted) =>
        TimeOnly.TryParse(posted, CultureInfo.InvariantCulture, out TimeOnly time) ? time : null;

    // Nothing there: what to enter. Something that isn't a time: "Enter a time." (Messages.Unreadable).
    private static string TimeProblem(string? posted, string whenEmpty) =>
        string.IsNullOrWhiteSpace(posted) ? whenEmpty : Messages.Unreadable(typeof(TimeOnly));
}
