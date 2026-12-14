using System.Collections.Concurrent;
using System.Globalization;
using System.Resources;

namespace SecretariArt.Client.Text;

// The islands' .resx words for plain C# that has no localizer injected (RulesSummary: the same code writes the server's
// first paint and runs in the browser), as the server's Resources/ResourceText does for its own files. Without a
// culture it reads the current one: the request's on the server, the one site.js started .NET with in the browser
// (<html lang>). An island always words for the person looking at it, so the current culture is the right one.
public static class Words
{
    private static readonly ConcurrentDictionary<Type, ResourceManager> Managers = new();

    public static string Get<TArea>(string key, CultureInfo? culture = null) =>
        Managers.GetOrAdd(typeof(TArea), area => new ResourceManager(area.FullName!, area.Assembly))
            .GetString(key, culture ?? CultureInfo.CurrentUICulture) ?? key;

    public static string Format<TArea>(string key, CultureInfo? culture, params object?[] args) =>
        string.Format(culture ?? CultureInfo.CurrentCulture, Get<TArea>(key, culture), args);
}
