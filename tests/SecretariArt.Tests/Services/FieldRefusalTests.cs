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
    // QA, W6: a select whose values are ids or minutes ([Choice]) says a crafted value is no option; a number box says
    // it isn't a whole number.
    [Theory]
    [InlineData(typeof(SessionFormViewModel), nameof(SessionFormViewModel.GroupId), "Choose one of the options.")]
    [InlineData(typeof(SessionFormViewModel), nameof(SessionFormViewModel.ClassroomId), "Choose one of the options.")]
    [InlineData(typeof(RulesViewModel), nameof(RulesViewModel.SlotMinutes), "Choose one of the options.")]
    [InlineData(typeof(RulesViewModel), nameof(RulesViewModel.MinSessionMinutes), "Enter a whole number.")]
    [InlineData(typeof(ClassroomViewModel), nameof(ClassroomViewModel.Capacity), "Enter a whole number.")]
    public void AnUnreadableValue_IsAnOptionForASelect_AndANumberForABox(Type model, string field, string expected)
    {
        var form = new EditContext(Activator.CreateInstance(model)!);
        var messages = new ValidationMessageStore(form);
        messages.Add(form.Field(field), $"The value 'xyz' is not valid for '{field}'.");

        Assert.Equal(expected, FieldMessages.Joined(form, field));
    }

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

    // Step 2: a charge's small forms post to endpoints. A field's refusal goes back to that form; any other is the
    // usual flash message at the top.
    [Theory]
    [InlineData("Amount", null, "pay-7")]
    [InlineData(null, "That charge was waived, so there's nothing to pay.", null)]
    public void AnEndpointsRefusal_GoesBackToItsForm_OnlyWhenItNamesAField(string? field, string? problem, string? form)
    {
        var flash = new FlashMessageService(new EphemeralDataProtectionProvider());
        var post = new DefaultHttpContext();
        ServiceResult result = field != null
            ? ServiceResult.Fail("That's more than the €40.00 still owed.", field)
            : ServiceResult.Fail("That charge was waived, so there's nothing to pay.");
        flash.Report(post, result, "pay-7", new Dictionary<string, string> { ["Amount"] = "50" });

        var page = new DefaultHttpContext();
        page.Request.Headers.Cookie = post.Response.Headers.SetCookie.Last()!.Split(';')[0];
        Assert.Equal(problem, flash.Take(page).Problem);
        FieldRefusal? refusal = flash.TakeRefusal(page);
        Assert.Equal(form, refusal?.Form);

        // What the charge's form makes of it: only its own, with the message, aria-invalid and what was typed.
        Assert.Null(refusal.For("pay-8"));
        FieldRefusal? mine = refusal.For("pay-7");
        Assert.Equal(field != null ? "That's more than the €40.00 still owed." : null, mine.MessageFor("Amount"));
        Assert.Equal(field != null ? "true" : null, mine.Invalid("Amount"));
        Assert.Null(mine.Invalid("PaidOn"));
        Assert.Equal(field != null ? "50" : "40.00", mine.Typed("Amount", "40.00"));
    }

    // A browser drops a cookie over 4 KB, and the refusal would vanish (review): the worst a crafted post can send (four
    // long fields and a long message, in Greek, which JSON would otherwise write as \uXXXX) still fits, and comes back.
    [Fact]
    public void AWorstCaseRefusal_StaysUnder4000Bytes_AndStillArrives()
    {
        var flash = new FlashMessageService(new EphemeralDataProtectionProvider());
        var post = new DefaultHttpContext();
        string greek = string.Concat(Enumerable.Repeat("Αιτιολογία ", 200));
        flash.Refuse(post, new FieldRefusal("waive-123456", "Reason", greek, new Dictionary<string, string>
        {
            ["Amount"] = greek, ["PaidOn"] = greek, ["Method"] = greek, ["Reference"] = greek,
        }));

        string cookie = post.Response.Headers.SetCookie.Last()!.Split(';')[0];
        Assert.True(cookie.Length < 4000, $"The cookie is {cookie.Length} bytes.");
        var page = new DefaultHttpContext();
        page.Request.Headers.Cookie = cookie;
        FieldRefusal? refusal = flash.TakeRefusal(page);
        Assert.Equal(FlashMessageService.MaxRefusalMessageLength, refusal?.Message.Length);
        Assert.Equal(FlashMessageService.MaxTypedLength, refusal?.Values["Reference"].Length);
    }

    // An "amount" too long to be one is refused plainly, and the "could mean" message never echoes a page of text.
    [Fact]
    public void AnAmountTooLongToBeOne_IsRefused_WithoutEchoingIt()
    {
        Assert.False(MoneyText.TryParse(new string('9', 5000) + ".250", out _, out string? unclear));
        Assert.Null(unclear);
        Assert.False(MoneyText.TryParse("1" + new string(' ', 5000) + ".250", out _, out unclear));
        Assert.Equal("“1.250” could mean 1250 or 1.25. Write whichever you mean, with no thousands separator.", unclear);
        Assert.False(MoneyText.TryParse("€ 1.250", out _, out unclear));
        Assert.StartsWith("“€ 1.250” could mean", unclear);
    }

    // Cutting text never leaves half of a character written as two UTF-16 units (an emoji).
    [Theory]
    [InlineData("abc", 5, "abc")]
    [InlineData("abcdef", 3, "abc")]
    [InlineData("ab😀cd", 3, "ab")]
    [InlineData("ab😀cd", 4, "ab😀")]
    [InlineData("abc", 0, "")]
    public void Cut_KeepsWholeCharacters(string text, int max, string expected) => Assert.Equal(expected, FieldRefusals.Cut(text, max));
}
