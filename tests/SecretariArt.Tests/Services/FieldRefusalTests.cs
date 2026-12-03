using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using SecretariArt.Components.Shared;
using SecretariArt.Extensions;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Services;

// Milestone 8: a refusal from a service can name its field, and the page then shows it under that field (linked as
// B14's messages are) instead of in the alert above the form.
public class FieldRefusalTests
{
    [Fact]
    public void ARefusal_NamesItsFieldOnlyWhenGivenOne()
    {
        Assert.Equal((false, "Taken.", "Name"), Parts(ServiceResult.Fail("Taken.", "Name")));
        Assert.Equal((false, "A clash.", null), Parts(ServiceResult.Fail("A clash.")));
        Assert.Null(ServiceResult.Ok("Saved.").Field);

        static (bool, string?, string?) Parts(ServiceResult r) => (r.Succeeded, r.Error, r.Field);
    }

    [Fact]
    public void AFieldsRefusal_GoesUnderThatField_AndLeavesNoAlert()
    {
        var form = new EditContext(new ClassroomViewModel());

        string? alert = form.ShowRefusal(ServiceResult.Fail("There's already a classroom called Hall.", nameof(ClassroomInput.Name)));

        Assert.Null(alert);
        Assert.Equal("There's already a classroom called Hall.", FieldMessages.Joined(form, nameof(ClassroomViewModel.Name)));
        // What a WebAssembly island is handed: the same message, by field.
        Assert.Equal("There's already a classroom called Hall.", FieldMessages.Of(form)[nameof(ClassroomViewModel.Name)]);
    }

    [Fact]
    public void AFieldTheFormCallsSomethingElse_IsRenamed()
    {
        var form = new EditContext(new RulesViewModel());

        string? alert = form.ShowRefusal(ServiceResult.Fail("Choose at least one teaching day.", nameof(RulesInput.TeachingDays)),
            new Dictionary<string, string> { [nameof(RulesInput.TeachingDays)] = nameof(RulesViewModel.Days) });

        Assert.Null(alert);
        Assert.Equal("Choose at least one teaching day.", FieldMessages.Joined(form, nameof(RulesViewModel.Days)));
    }

    [Fact]
    public void ARefusalWithNoField_OrOneTheFormHasnt_GoesToTheAlert()
    {
        var form = new EditContext(new ClassroomViewModel());

        Assert.Equal("Hall is taken.", form.ShowRefusal(ServiceResult.Fail("Hall is taken.")));
        // A field this form doesn't show would leave the message nowhere: the alert says it instead.
        Assert.Equal("Odd.", form.ShowRefusal(ServiceResult.Fail("Odd.", "NoSuchField")));
        Assert.Empty(FieldMessages.Of(form));
    }

    [Fact]
    public void AFieldRefusal_SurvivesTheRedirect_ForThePageNotTheTopOfIt()
    {
        var flash = new FlashMessageService(new EphemeralDataProtectionProvider());
        var post = new DefaultHttpContext();
        flash.Refuse(post, new FieldRefusal("availability-3", "To", "The end time must be after the start time.",
            new Dictionary<string, string> { ["Day"] = "Monday", ["From"] = "12:00", ["To"] = "09:00" }));

        var page = new DefaultHttpContext();
        page.Request.Headers.Cookie = post.Response.Headers.SetCookie.Last()!.Split(';')[0];

        // The layout's flash messages take theirs first: nothing for the top of the page, and the page still gets its own.
        Assert.Equal((null, null), flash.Take(page));
        FieldRefusal? refusal = flash.TakeRefusal(page);
        Assert.NotNull(refusal);
        Assert.Equal(("availability-3", "To", "The end time must be after the start time."), (refusal.Form, refusal.Field, refusal.Message));
        Assert.Equal("09:00", refusal.Values["To"]);
        // Shown once: the cookie is deleted.
        Assert.Contains("expires=Thu, 01 Jan 1970", page.Response.Headers.SetCookie.ToString());
    }
}
