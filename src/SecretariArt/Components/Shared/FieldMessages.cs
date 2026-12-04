using System.Linq.Expressions;
using Microsoft.AspNetCore.Components.Forms;
using SecretariArt.Services;
using SecretariArt.ViewModels;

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
    public static string? Joined(EditContext form, string field) => Joined(form, form.Field(field));

    // A value the form couldn't read ("1.5" for a whole number) leaves the field empty, so [Required] adds its message
    // too; only ours for the unreadable value shows ("Enter a whole number.", Messages.Unreadable), not Blazor's
    // "The value '1.5' is not valid for 'Capacity'." (milestone 8).
    public static string? Joined(EditContext form, FieldIdentifier field)
    {
        string[] messages = form.GetValidationMessages(field).ToArray();
        if (messages.Any(Messages.IsUnreadable))
        {
            return field.Model.GetType().GetProperty(field.FieldName) is { } property
                ? Messages.Unreadable(property)
                : Messages.Unreadable(typeof(string));
        }
        return messages.Length == 0 ? null : string.Join(" ", messages);
    }

    // A message the page adds after checking more than the model's attributes can (an amount MoneyText can't read),
    // on the field it belongs to: FieldMessage and Of then show it, linked to the field, which is marked invalid.
    public static void AddMessage(this EditContext form, string field, string message)
    {
        new ValidationMessageStore(form).Add(form.Field(field), message);
        form.NotifyValidationStateChanged();
    }

    // A refusal from the service: under its field when it names one this form has (by the same name, or renamed by
    // `fields`: the service's name → the view model's), so it shows and links like the model's own messages; null is
    // then returned. Otherwise its text is returned, for the page's alert above the form (a clash in the timetable).
    public static string? ShowRefusal(this EditContext form, ServiceResult result, IReadOnlyDictionary<string, string>? fields = null)
    {
        string? field = result.Field is string named ? fields?.GetValueOrDefault(named) ?? named : null;
        if (field == null || form.Model.GetType().GetProperty(field) == null)
        {
            return result.Error;
        }
        form.AddMessage(field, result.Error ?? "");
        return null;
    }

    // aria-invalid for a field the form's input components don't cover (plain checkboxes, InputRadio): "true" when it
    // has a message, null (no attribute) otherwise.
    public static string? Invalid<TValue>(this EditContext form, Expression<Func<TValue>> field) =>
        form.GetValidationMessages(FieldIdentifier.Create(field)).Any() ? "true" : null;
}
