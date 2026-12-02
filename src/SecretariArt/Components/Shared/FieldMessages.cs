using Microsoft.AspNetCore.Components.Forms;

namespace SecretariArt.Components.Shared;

// After a refused post, each field's first message by property name ("CancelHours" → "Enter 0 to 72 hours."). A
// WebAssembly island can't see the form's EditContext, so the page hands it these as a dictionary and the island shows
// them with FieldError (SecretariArt.Client). A message comparing two fields is named after one of them too.
public static class FieldMessages
{
    public static Dictionary<string, string> Of(EditContext form) =>
        form.Model.GetType().GetProperties()
            .Select(p => (p.Name, Message: form.GetValidationMessages(form.Field(p.Name)).FirstOrDefault()))
            .Where(m => m.Message != null)
            .ToDictionary(m => m.Name, m => m.Message!);
}
