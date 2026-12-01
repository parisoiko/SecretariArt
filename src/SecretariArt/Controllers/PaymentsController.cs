using Microsoft.AspNetCore.Mvc;
using SecretariArt.Extensions;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Controllers;

// One student's page in the books: their charges, payments and discounts. Moves to Blazor in step 15b.
[Route("admin/{organizationId:int}/payments")]
public class PaymentsController(
    IOrganizationService organizations, IBillingService billing, IPaymentSetupService setup)
    : OrganizationAdminController(organizations)
{
    // ---- A student's page (the books, prices, settings and check-ins are Blazor pages: Components/Pages/Admin/Payments*) ----

    [HttpGet("students/{studentId}")]
    public Task<IActionResult> Student(string studentId) => StudentPageAsync(studentId);

    // The student's page; after a refused form, shown again with what was typed and the problem next to it.
    private async Task<IActionResult> StudentPageAsync(string studentId, Action<StatementViewModel>? refused = null)
    {
        Statement? statement = await billing.GetStatementAsync(OrganizationId, studentId);
        if (statement == null)
        {
            return NotFound();
        }
        PriceList prices = await setup.GetPricesAsync(OrganizationId);
        var model = new StatementViewModel
        {
            Statement = statement, NamedDiscounts = await setup.GetDiscountsAsync(OrganizationId),
            Courses = prices.Courses, Bundles = prices.Bundles,
            NewCharge = new ChargeFormViewModel { DueOn = statement.Today.AddDays(PaymentDefaults.LateChargeDays) },
        };
        refused?.Invoke(model);
        return View(nameof(Student), model);
    }

    [HttpPost("payments/{paymentId:int}/delete")]
    public async Task<IActionResult> DeletePayment(int paymentId, string studentId) =>
        ReportAndRedirect(await billing.DeletePaymentAsync(OrganizationId, paymentId), nameof(Student), new { studentId });

    [HttpPost("charges/{chargeId:int}")]
    public async Task<IActionResult> UpdateCharge(int chargeId, EditChargeViewModel model) =>
        await BackToChargeAsync(ModelState.IsValid
            ? await billing.UpdateChargeAsync(OrganizationId, chargeId, model.Amount!.Value, model.DueOn!.Value)
            : ServiceResult.Fail(FirstError()), chargeId, null);

    [HttpPost("charges/{chargeId:int}/waive")]
    public async Task<IActionResult> Waive(int chargeId, WaiveViewModel model)
    {
        ServiceResult result = ModelState.IsValid
            ? await billing.WaiveChargeAsync(OrganizationId, chargeId, model.Reason)
            : ServiceResult.Fail(FirstError());
        if (!result.Succeeded && await billing.FindChargeAsync(OrganizationId, chargeId) is Charge charge)
        {
            return await StudentPageAsync(charge.StudentId, page =>
                (page.FormKey, page.FormError, page.WaiveReason) = ($"waive-{chargeId}", result.Error, model.Reason));
        }
        return await BackToChargeAsync(result, chargeId, null);
    }

    [HttpPost("students/{studentId}/charges")]
    public async Task<IActionResult> AddCharge(string studentId, [Bind(Prefix = "NewCharge")] ChargeFormViewModel model)
    {
        // Every missing field is shown at once, next to the field (QA, P6).
        ServiceResult result = ModelState.IsValid
            ? await billing.AddChargeAsync(OrganizationId, studentId, model.ToInput())
            : ServiceResult.Fail("");
        return result.Succeeded
            ? ReportAndRedirect(result, nameof(Student), new { studentId })
            : await StudentPageAsync(studentId, page => (page.NewCharge, page.FormKey, page.FormError) = (model, "charge", result.Error));
    }

    [HttpPost("students/{studentId}/discounts")]
    public async Task<IActionResult> GiveDiscount(string studentId, GiveDiscountViewModel model)
    {
        ServiceResult result = ModelState.IsValid
            ? await setup.GiveDiscountAsync(OrganizationId, studentId, model.ToInput())
            : ServiceResult.Fail(FirstError());
        return result.Succeeded
            ? ReportAndRedirect(result, nameof(Student), new { studentId })
            : await StudentPageAsync(studentId, page => (page.Discount, page.FormKey, page.FormError) = (model, "discount", result.Error));
    }

    [HttpPost("student-discounts/{studentDiscountId:int}/remove")]
    public async Task<IActionResult> RemoveDiscount(int studentDiscountId, string studentId) =>
        ReportAndRedirect(await setup.RemoveStudentDiscountAsync(OrganizationId, studentDiscountId), nameof(Student), new { studentId });

    // ---- Helpers ----

    // After changing a charge, back to where the admin was: the books, or the student's page.
    private async Task<IActionResult> BackToChargeAsync(ServiceResult result, int chargeId, string? returnUrl)
    {
        this.Report(result);
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }
        var charge = await billing.FindChargeAsync(OrganizationId, chargeId);
        return charge == null
            ? LocalRedirect($"/admin/{OrganizationId}/payments")
            : RedirectToAction(nameof(Student), OrganizationRoute(new { studentId = charge.StudentId }));
    }

    private string FirstError() =>
        ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrEmpty(m))
        ?? "Check the form and try again.";
}
