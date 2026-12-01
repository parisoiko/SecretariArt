using System.Globalization;
using SecretariArt.Authorization;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Extensions;

public static class PaymentEndpoints
{
    // "Record payment" (Components/Shared/RecordPayment.razor): a small form on every unpaid charge, on the books and on
    // a student's page, posting here, at the address the MVC action had. An endpoint rather than a form of each page:
    // the books can show dozens of charges, and the form has to come back to whichever page it was on (ReturnUrl).
    // Replaces PaymentsController.RecordPayment.
    public static void MapPaymentEndpoints(this WebApplication app) =>
        app.MapPost("/admin/{organizationId:int}/payments/charges/{chargeId:int}/payments",
                async (int organizationId, int chargeId, HttpRequest request, IBillingService billing, FlashMessageService flash) =>
                {
                    IFormCollection form = await request.ReadFormAsync();
                    (PaymentInput? input, string? problem) = Read(form);
                    ServiceResult result = input != null
                        ? await billing.RecordPaymentAsync(organizationId, chargeId, input, request.HttpContext.User.UserId())
                        : ServiceResult.Fail(problem!);
                    flash.Report(request.HttpContext, result);

                    // Back to where the admin was: the books, or the student's page (at that charge).
                    string? returnUrl = form["ReturnUrl"];
                    if (LocalUrls.IsLocal(returnUrl))
                    {
                        return Results.LocalRedirect(LocalUrls.OrHome(returnUrl));
                    }
                    Charge? charge = await billing.FindChargeAsync(organizationId, chargeId);
                    return Results.LocalRedirect(charge == null
                        ? $"/admin/{organizationId}/payments"
                        : $"/admin/{organizationId}/payments/students/{charge.StudentId}");
                })
            // The policy reads {organizationId} from this address, as for the admin pages.
            .RequireAuthorization(Policies.OrganizationAdmin)
            .RequireAntiforgeryToken();

    // The form's fields, or what's wrong with the first one that's missing or unreadable. (The service checks the
    // rest: more than is owed, a date in the future.)
    private static (PaymentInput? Input, string? Problem) Read(IFormCollection form)
    {
        if (!MoneyText.TryParse(form["Amount"], out decimal? amount, out string? unclear))
        {
            return (null, unclear ?? "Enter the amount as a number, e.g. 12.50.");
        }
        if (amount is not decimal received)
        {
            return (null, "Enter the amount received.");
        }
        if (!DateOnly.TryParseExact(form["PaidOn"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly paidOn))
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
}
