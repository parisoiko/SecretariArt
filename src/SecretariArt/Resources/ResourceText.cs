using System.Collections.Concurrent;
using System.Globalization;
using System.Resources;

namespace SecretariArt.Resources;

// The same .resx files and keys as an injected IStringLocalizer of an area, for the few places that can't have one
// injected or must word something in a language given explicitly (Greek step 2):
// - validation attributes, which read a static property each time they word a message (ViewModels/Messages);
// - PasswordRules and PlainIdentityErrors, which the form's attributes and Identity share;
// - text worded for someone else, away from their request: an account email, built in the worker in the language of
//   the page it was asked from (plan, default 4: an explicit language, never the thread's).
// Without a culture it reads the current request's (CultureInfo.CurrentUICulture), as IStringLocalizer does. A key
// that isn't there comes back as itself, as IStringLocalizer's does; GreekResourcesTests checks every key used here.
public static class ResourceText
{
    private static readonly ConcurrentDictionary<Type, ResourceManager> Managers = new();

    public static string Get<TArea>(string key, CultureInfo? culture = null) =>
        Managers.GetOrAdd(typeof(TArea), area => new ResourceManager(area.FullName!, area.Assembly))
            .GetString(key, culture ?? CultureInfo.CurrentUICulture) ?? key;

    // "{0}" filled in, numbers written the culture's way.
    public static string Format<TArea>(string key, CultureInfo? culture, params object?[] args) =>
        string.Format(culture ?? CultureInfo.CurrentCulture, Get<TArea>(key, culture), args);

    // "1 class", "4 classes" / "1 ώρα μαθήματος", "4 ώρες μαθήματος": Key.One or Key.Other with the count as {0}, as
    // T.Plural does for an injected localizer.
    public static string Plural<TArea>(string key, int count, CultureInfo? culture) =>
        Format<TArea>(key + (count == 1 ? SecretariArt.Client.Text.Plurals.One : SecretariArt.Client.Text.Plurals.Other), culture, count);

    // "a, b and c" / "α, β και γ": a list in a sentence, with the language's "and" (no comma before it in either).
    public static string AndList(IReadOnlyList<string> items, CultureInfo? culture = null) =>
        items.Count <= 1
            ? string.Concat(items)
            : Format<SharedText>("List.And", culture, string.Join(", ", items.Take(items.Count - 1)), items[^1]);
}
