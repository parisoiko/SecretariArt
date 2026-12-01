using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace SecretariArt.Extensions;

// MVC's side of MoneyText: decimal fields of the MVC forms that are left (the student's page in the books, until
// step 15b) are read the same way as the Blazor ones.
public class DecimalModelBinder : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        ValueProviderResult value = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
        if (value == ValueProviderResult.None)
        {
            return Task.CompletedTask;
        }
        bindingContext.ModelState.SetModelValue(bindingContext.ModelName, value);

        if (MoneyText.TryParse(value.FirstValue, out decimal? parsed, out string? unclear))
        {
            if (parsed is decimal amount)
            {
                bindingContext.Result = ModelBindingResult.Success(amount);
            }
            else if (bindingContext.ModelType == typeof(decimal))
            {
                // Empty: null for decimal? ([Required] says what's missing); an error for a plain decimal.
                bindingContext.ModelState.TryAddModelError(bindingContext.ModelName, Message(bindingContext));
            }
            return Task.CompletedTask;
        }

        bindingContext.ModelState.TryAddModelError(bindingContext.ModelName, unclear ?? Message(bindingContext));
        return Task.CompletedTask;
    }

    // "Enter the amount as a number, e.g. 12.50." or, for a percentage, "e.g. 25 or 12.5" (QA, P13).
    private static string Message(ModelBindingContext context)
    {
        string? name = context.ModelMetadata.DisplayName?.Replace(" (€)", "").ToLowerInvariant();
        return name == null
            ? "Enter amounts as numbers, e.g. 12.50."
            : $"Enter the {name} as a number, e.g. {(name.Contains("percent") ? "25 or 12.5" : "12.50")}.";
    }
}

public class DecimalModelBinderProvider : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context) =>
        context.Metadata.UnderlyingOrModelType == typeof(decimal) ? new DecimalModelBinder() : null;
}
