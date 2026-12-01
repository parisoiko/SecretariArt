using System.Globalization;
using SecretariArt.Authorization;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Extensions;

public static class PaymentEndpoints
{
    // The small forms on each charge, at the addresses the MVC actions had: "Record payment"
    // (Components/Shared/RecordPayment.razor, on the books and a student's page), and "Change" and "Waive"
    // (Components/Shared/ChargeCard.razor). Endpoints rather than forms of the pages: every charge has its own form
    // with its own fields, and one shared form would post every charge's fields at once (as the course page's
    // "Add students" in step 11). Replaces PaymentsController.RecordPayment, UpdateCharge and Waive.
    public static void MapPaymentEndpoints(this WebApplication app)
    {
        // The policy reads {organizationId} from these addresses, as for the admin pages.
        RouteGroupBuilder charges = app.MapGroup("/admin/{organizationId:int}/payments/charges/{chargeId:int}")
            .RequireAuthorization(Policies.OrganizationAdmin);

        charges.MapPost("/payments",
                async (int organizationId, int chargeId, HttpRequest request, IBillingService billing, FlashMessageService flash) =>
                {
                    IFormCollection form = await request.ReadFormAsync();
                    (PaymentInput? input, string? problem) = ReadPayment(form);
                    flash.Report(request.HttpContext, input != null
                        ? await billing.RecordPaymentAsync(organizationId, chargeId, input, request.HttpContext.User.UserId())
                        : ServiceResult.Fail(problem!));

                    // Back to where the admin was: the books (with their filter) or the student's page, only inside the site.
                    string? returnUrl = form["ReturnUrl"];
                    return LocalUrls.IsLocal(returnUrl)
                        ? Results.LocalRedirect(LocalUrls.OrHome(returnUrl))
                        : await BackToChargeAsync(organizationId, chargeId, billing);
                })
            .RequireAntiforgeryToken();

        charges.MapPost("",
                async (int organizationId, int chargeId, HttpRequest request, IBillingService billing, FlashMessageService flash) =>
                {
                    IFormCollection form = await request.ReadFormAsync();
                    ServiceResult result =
                        !MoneyText.TryParse(form["Amount"], out decimal? amount, out string? unclear) ? ServiceResult.Fail(unclear ?? "Enter the amount as a number, e.g. 12.50.")
                        : amount is not decimal value ? ServiceResult.Fail("Enter the amount.")
                        : !TryDate(form["DueOn"], out DateOnly dueOn) ? ServiceResult.Fail("Enter the due date.")
                        : await billing.UpdateChargeAsync(organizationId, chargeId, value, dueOn);
                    flash.Report(request.HttpContext, result);
                    return await BackToChargeAsync(organizationId, chargeId, billing);
                })
            .RequireAntiforgeryToken();

        charges.MapPost("/waive",
                async (int organizationId, int chargeId, HttpRequest request, IBillingService billing, FlashMessageService flash) =>
                {
                    string reason = (await request.ReadFormAsync())["Reason"].ToString().Trim();
                    ServiceResult result =
                        reason.Length == 0 ? ServiceResult.Fail("Say why it's waived: the student sees it.")
                        : reason.Length > RejectionReasons.MaxLength ? ServiceResult.Fail($"Keep the reason to {RejectionReasons.MaxLength} characters.")
                        : await billing.WaiveChargeAsync(organizationId, chargeId, reason);
                    flash.Report(request.HttpContext, result);
                    return await BackToChargeAsync(organizationId, chargeId, billing);
                })
            .RequireAntiforgeryToken();
    }

    // The student's page, at the charge; or the books if there's no such charge here.
    private static async Task<IResult> BackToChargeAsync(int organizationId, int chargeId, IBillingService billing) =>
        await billing.FindChargeAsync(organizationId, chargeId) is Charge charge
            ? Results.LocalRedirect($"/admin/{organizationId}/payments/students/{charge.StudentId}#charge-{chargeId}")
            : Results.LocalRedirect($"/admin/{organizationId}/payments");

    // The payment form's fields, or what's wrong with the first one that's missing or unreadable. (The service checks
    // the rest: more than is owed, a date in the future.)
    private static (PaymentInput? Input, string? Problem) ReadPayment(IFormCollection form)
    {
        if (!MoneyText.TryParse(form["Amount"], out decimal? amount, out string? unclear))
        {
            return (null, unclear ?? "Enter the amount as a number, e.g. 12.50.");
        }
        if (amount is not decimal received)
        {
            return (null, "Enter the amount received.");
        }
        if (!TryDate(form["PaidOn"], out DateOnly paidOn))
        {
            return (null, "Enter the date it was paid.");
        }
        if (!Enum.TryParse(form["Method"], out PaymentMethod method) || !Enum.IsDefined(method))
        {
            return (null, "Choose how it was paid.");
        }
        string? reference = string.IsNullOrWhiteSpace(form["Reference"]) ? null : form["Reference"].ToString().Trim();
        if (reference?.Length > 100)
        {
            return (null, "Keep the receipt or reference to 100 characters.");
        }
        return (new PaymentInput(received, paidOn, method, reference), null);
    }

    // "2026-12-05", as a date field sends it.
    private static bool TryDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
