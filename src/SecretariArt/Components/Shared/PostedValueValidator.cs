using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace SecretariArt.Components.Shared;

// Put inside an EditForm whose model comes from [SupplyParameterFromForm(FormName = "…")] (a page with several forms):
// <PostedValueValidator Prefix="Input" />. A value that can't be read ("abc" or "1.5" in a whole-number box, only by
// tampering) then gets our "Enter a whole number." (Messages.Unreadable) instead of the empty-box message. Scalar
// fields only (numbers, dates, times, choices): not lists or rows of the model, whose posted names are indexed.
//
// Why: with a FormName on the parameter, Blazor's form mapping doesn't hand its "The value 'abc' is not valid" errors to
// the EditForm (the same model without a FormName does, which is how Rules and Add classroom get it). The field is just
// left empty, so [Required] spoke for it (QA, W3). This adds the mapping's own message for each field that was posted
// with something but came out empty, and FieldMessages.Joined turns it into ours as it does for the other forms.
public class PostedValueValidator : ComponentBase, IDisposable
{
    [CascadingParameter] private EditContext EditContext { get; set; } = default!;
    [CascadingParameter] private HttpContext? HttpContext { get; set; }

    // The name the page's [SupplyParameterFromForm] property has: the posted fields are "{Prefix}.{Property}".
    [Parameter, EditorRequired] public string Prefix { get; set; } = "";

    private ValidationMessageStore? store;

    protected override void OnInitialized()
    {
        if (EditContext == null)
        {
            throw new InvalidOperationException($"{nameof(PostedValueValidator)} must be inside an EditForm.");
        }
        store = new ValidationMessageStore(EditContext);
        EditContext.OnValidationRequested += Check;
    }

    private void Check(object? sender, ValidationRequestedEventArgs e)
    {
        store!.Clear();
        if (HttpContext is not { Request.HasFormContentType: true } http)
        {
            return;
        }
        object model = EditContext.Model;
        foreach (var property in model.GetType().GetProperties())
        {
            Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            // Text can't be unreadable, an unticked box posts nothing, and an indexer has no field of its own.
            if (type == typeof(string) || type == typeof(bool) || !property.CanRead || property.GetIndexParameters().Length > 0)
            {
                continue;
            }
            string posted = http.Request.Form[$"{Prefix}.{property.Name}"].ToString();
            if (posted.Trim().Length > 0 && property.GetValue(model) == null)
            {
                store.Add(EditContext.Field(property.Name), $"The value '{posted}' is not valid for '{property.Name}'.");
            }
        }
    }

    public void Dispose()
    {
        if (EditContext != null)
        {
            EditContext.OnValidationRequested -= Check;
        }
    }
}
