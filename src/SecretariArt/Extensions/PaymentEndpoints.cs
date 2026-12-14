using System.Globalization;
using Microsoft.Extensions.Localization;
using SecretariArt.Authorization;
using SecretariArt.Components.Shared;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Extensions;

public static class PaymentEndpoints
{
    // The small forms on each charge, at the addresses the MVC actions had: "Record payment"
    // (Components/Shared/RecordPayment.razor, on the books and a student's page), and "Change" and "Waive"
    // (Components/Shared/ChargeCard.razor). Endpoints rather than forms of the pages: every charge has its own form
    // with its own fields, and one shared form would post every charge's fields at once (as the course page's
    // "Add students" in step 11). Replaces PaymentsController.RecordPayment, UpdateCharge and Waive.
    //
    // A refusal that belongs to one field (an amount more than is owed, a date in the future, no reason) goes back to
    // that charge's form, open, under the field, with what was typed (milestone 8). Any other (the charge was waived
    // meanwhile) is a flash message, as before. All of them in the admin's language (Greek step 5).
    public static void MapPaymentEndpoints(this WebApplication app)
    {
        // The policy reads {organizationId} from these addresses, as for the admin pages.
        RouteGroupBuilder charges = app.MapGroup("/admin/{organizationId:int}/payments/charges/{chargeId:int}")
            .RequireAuthorization(Policies.OrganizationAdmin)
            // Each post tells the student (bell and email).
            .RequireRateLimiting(RateLimitPolicies.NotifyingChanges);

        charges.MapPost("/payments",
                async (int organizationId, int chargeId, HttpRequest request, IBillingService billing, FlashMessageService flash,
                    IStringLocalizer<PaymentsText> T) =>
                {
                    IFormCollection form = await request.ReadFormAsync();
                    ServiceResult result = ReadPayment(form, T, out PaymentInput? input)
                        ?? await billing.RecordPaymentAsync(organizationId, chargeId, input!, request.HttpContext.User.UserId());
                    flash.Report(request.HttpContext, result, RecordPayment.FormId(chargeId), Typed(form,
                        (nameof(PaymentInput.Amount), MaxAmountLength), (nameof(PaymentInput.PaidOn), MaxDateLength),
                        (nameof(PaymentInput.Method), MaxMethodLength), (nameof(PaymentInput.Reference), MaxReferenceLength)));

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
                    const string amountField = nameof(ChargeInput.Amount), dueField = nameof(ChargeInput.DueOn);
                    ServiceResult result =
                        !MoneyText.TryParse(form[amountField], out decimal? amount, out string? unclear) ? ServiceResult.Fail(unclear ?? Messages.AmountAsNumber, amountField)
                        : amount is not decimal value ? ServiceResult.Fail(Messages.EnterAmount, amountField)
                        : !TryDate(form[dueField], out DateOnly dueOn) ? ServiceResult.Fail(Messages.EnterDueDate, dueField)
                        : await billing.UpdateChargeAsync(organizationId, chargeId, value, dueOn);
                    flash.Report(request.HttpContext, result, ChargeCard.ChangeFormId(chargeId),
                        Typed(form, (amountField, MaxAmountLength), (dueField, MaxDateLength)));
                    return await BackToChargeAsync(organizationId, chargeId, billing);
                })
            .RequireAntiforgeryToken();

        charges.MapPost("/waive",
                async (int organizationId, int chargeId, HttpRequest request, IBillingService billing, FlashMessageService flash,
                    IStringLocalizer<PaymentsText> T) =>
                {
                    IFormCollection form = await request.ReadFormAsync();
                    string reason = form[RejectionReasons.Field].ToString().Trim();
                    ServiceResult result =
                        reason.Length == 0 ? ServiceResult.Fail(T["Waive.SayWhy"], RejectionReasons.Field)
                        : reason.Length > RejectionReasons.MaxLength ? ServiceResult.Fail(T["Waive.TooLong", RejectionReasons.MaxLength], RejectionReasons.Field)
                        : await billing.WaiveChargeAsync(organizationId, chargeId, reason);
                    flash.Report(request.HttpContext, result, ChargeCard.WaiveFormId(chargeId),
                        Typed(form, (RejectionReasons.Field, RejectionReasons.MaxLength)));
                    return await BackToChargeAsync(organizationId, chargeId, billing);
                })
            .RequireAntiforgeryToken();
    }

    // How much of each field a refused form gets back, in the flash cookie: what the field allows, and for an amount
    // enough to show what was typed ("1.250,00"), which its message may be about.
    private const int MaxAmountLength = 30, MaxDateLength = 10, MaxMethodLength = 20, MaxReferenceLength = 100;

    // The student's page, at the charge; or the books if there's no such charge here.
    private static async Task<IResult> BackToChargeAsync(int organizationId, int chargeId, IBillingService billing) =>
        await billing.FindChargeAsync(organizationId, chargeId) is Charge charge
            ? Results.LocalRedirect($"/admin/{organizationId}/payments/students/{charge.StudentId}#charge-{chargeId}")
            : Results.LocalRedirect($"/admin/{organizationId}/payments");

    // Null with the payment form's fields read; or a refusal naming the first one that's missing or unreadable. (The
    // service checks the rest: more than is owed, a date in the future.)
    private static ServiceResult? ReadPayment(IFormCollection form, IStringLocalizer<PaymentsText> T, out PaymentInput? input)
    {
        input = null;
        if (!MoneyText.TryParse(form[nameof(PaymentInput.Amount)], out decimal? amount, out string? unclear))
        {
            return ServiceResult.Fail(unclear ?? Messages.AmountAsNumber, nameof(PaymentInput.Amount));
        }
        if (amount is not decimal received)
        {
            return ServiceResult.Fail(T["Pay.EnterAmount"], nameof(PaymentInput.Amount));
        }
        if (!TryDate(form[nameof(PaymentInput.PaidOn)], out DateOnly paidOn))
        {
            return ServiceResult.Fail(T["Pay.EnterDate"], nameof(PaymentInput.PaidOn));
        }
        if (!Enum.TryParse(form[nameof(PaymentInput.Method)], out PaymentMethod method) || !Enum.IsDefined(method))
        {
            return ServiceResult.Fail(T["Pay.ChooseMethod"], nameof(PaymentInput.Method));
        }
        string typedReference = form[nameof(PaymentInput.Reference)].ToString().Trim();
        string? reference = typedReference.Length == 0 ? null : typedReference;
        if (reference?.Length > MaxReferenceLength)
        {
            return ServiceResult.Fail(T["Pay.ReferenceTooLong", MaxReferenceLength], nameof(PaymentInput.Reference));
        }
        input = new PaymentInput(received, paidOn, method, reference);
        return null;
    }

    // What was typed in these fields, trimmed and cut to their length, for a refused form to show again.
    private static Dictionary<string, string> Typed(IFormCollection form, params (string Field, int MaxLength)[] fields) =>
        fields.ToDictionary(f => f.Field, f => FieldRefusals.Cut(form[f.Field].ToString().Trim(), f.MaxLength));

    // "2026-12-05", as a date field sends it.
    private static bool TryDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
