using System.Linq.Expressions;
using Microsoft.AspNetCore.Components.Forms;

namespace SecretariArt.Components.Shared;

// After a refused post, each field's messages by property name ("CancelHours" → "Enter 0 to 72 hours."). A
// WebAssembly island can't see the form's EditContext, so the page hands it these as a dictionary and the island shows
// them with FieldError (SecretariArt.Client). A message comparing two fields is named after one of them too.
public static class FieldMessages
{
    public static Dictionary<string, string> Of(EditContext form) =>
        form.Model.GetType().GetProperties()
            .Select(p => (p.Name, Message: Joined(form, p.Name)))
            .Where(m => m.Message != null)
            .ToDictionary(m => m.Name, m => m.Message!);

    // All of a field's messages in one, as FieldMessage shows them; null when there are none.
    public static string? Joined(EditContext form, string field)
    {
        string[] messages = form.GetValidationMessages(form.Field(field)).ToArray();
        return messages.Length == 0 ? null : string.Join(" ", messages);
    }

    // A message the page adds after checking more than the model's attributes can (an amount MoneyText can't read),
    // on the field it belongs to: FieldMessage and Of then show it, linked to the field, which is marked invalid.
    public static void AddMessage(this EditContext form, string field, string message)
    {
        new ValidationMessageStore(form).Add(form.Field(field), message);
        form.NotifyValidationStateChanged();
    }

    // aria-invalid for a field the form's input components don't cover (plain checkboxes, InputRadio): "true" when it
    // has a message, null (no attribute) otherwise.
    public static string? Invalid<TValue>(this EditContext form, Expression<Func<TValue>> field) =>
        form.GetValidationMessages(FieldIdentifier.Create(field)).Any() ? "true" : null;
}
