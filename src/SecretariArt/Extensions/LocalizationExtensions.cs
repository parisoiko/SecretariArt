using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Options;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Extensions;

// Section "Localization".
public class LocalizationSettings
{
    // Greek alongside English (Greek milestone). On everywhere since step 8 (it was on only in Development and QA
    // while the translation was under way). Kept as a setting so a deployment can turn it off: then the site is
    // English only, with no switch, and neither the language cookie nor a Greek browser can choose Greek.
    public bool Greek { get; set; } = true;
}

// Which language each request is in (Greek milestone, owner Q1 A and Q2 A), in this order:
// 1. the language cookie: the switch at the top of every page sets it, and so does signing in, from the account;
// 2. the browser's languages (Accept-Language): Greek if Greek comes before English there, English otherwise;
// 3. English.
// Pages read the culture as CultureInfo.CurrentUICulture (IStringLocalizer does). Code that words something for
// someone else, or runs without a request (the workers), takes a language explicitly instead (plan, default 4).
public static class LocalizationExtensions
{
    public static IServiceCollection AddSecretariArtLocalization(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<LocalizationSettings>(configuration.GetSection("Localization"));
        // The .resx files: Resources/ (one per area, keyed by short English names) and the client project's Resources/.
        services.AddLocalization();
        services.AddScoped<ILanguageService, LanguageService>();
        services.AddOptions<RequestLocalizationOptions>().Configure<IOptions<LocalizationSettings>>((options, settings) =>
        {
            CultureInfo[] cultures = settings.Value.Greek
                ? [Languages.EnglishCulture, Languages.GreekCulture]
                : [Languages.EnglishCulture];
            options.DefaultRequestCulture = new RequestCulture(Languages.EnglishCulture);
            options.SupportedCultures = cultures;
            options.SupportedUICultures = cultures;
            // No ?culture= in addresses: a link someone shares opens in the reader's own language.
            options.RequestCultureProviders = [new CookieRequestCultureProvider(), new LanguageHeaderCultureProvider()];
        });
        return services;
    }

    // Before the error pages, so a 404 or 429 page run again for /error/{code} is in the visitor's language too.
    public static WebApplication UseSecretariArtLocalization(this WebApplication app)
    {
        app.UseRequestLocalization();
        return app;
    }

    // The switch ("Ελληνικά | English", Components/Shared/LanguageSwitch.razor) posts here, signed in or out. It sets the
    // cookie and, for someone signed in, saves the choice on the account, then goes back to the page it came from.
    public const string SwitchPath = "/language";

    public static void MapLanguageEndpoints(this WebApplication app) =>
        app.MapPost(SwitchPath, async (HttpContext http, ILanguageService languages, IOptions<LocalizationSettings> settings) =>
                {
                    // Greek off: there is no switch to post from.
                    if (!settings.Value.Greek)
                    {
                        return Results.NotFound();
                    }
                    IFormCollection form = await http.Request.ReadFormAsync();
                    string? language = form["language"];
                    string? returnUrl = form["returnUrl"];
                    if (!Languages.IsKnown(language))
                    {
                        return Results.BadRequest();
                    }
                    if (http.User.FindFirstValue(ClaimTypes.NameIdentifier) is string userId)
                    {
                        await languages.SaveAsync(userId, language!);
                        LanguageCookie.ForgetChosen(http);
                    }
                    else
                    {
                        // Signed out: remembered as pressed just now, so signing in next keeps it (owner, 11 Dec).
                        LanguageCookie.MarkChosen(http, language!);
                    }
                    LanguageCookie.Append(http, language!);
                    // Only ever back into the site (LocalUrls): the address came from the form.
                    return Results.LocalRedirect(LocalUrls.OrHome(returnUrl));
                })
            .AllowAnonymous()
            .RequireAntiforgeryToken()
            // A post anyone can script (each one writes to the database when signed in): its own small limit.
            .RequireRateLimiting(RateLimitPolicies.ChangeLanguage);
}

// The browser's remembered language: ASP.NET Core's culture cookie (".AspNetCore.Culture"), which the first of the
// request culture providers reads.
public static class LanguageCookie
{
    public static readonly string Name = CookieRequestCultureProvider.DefaultCookieName;

    public static void Append(HttpContext http, string language)
    {
        CultureInfo culture = Languages.Culture(language);
        http.Response.Cookies.Append(Name, CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)), new CookieOptions
        {
            Path = "/",
            // A year: the choice outlives signing out (owner, Q1 A: "this browser remembers it").
            Expires = DateTimeOffset.UtcNow.AddYears(1),
            // Only the server reads it; the page's scripts take the language from <html lang>.
            HttpOnly = true,
            Secure = http.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            // A choice the person made, needed for the site to work in their language: not a tracking cookie.
            IsEssential = true,
        });
    }

    // "Chosen just now": the switch pressed while signed out (owner, 11 Dec: someone who picks Ελληνικά on Sign in and
    // then signs in keeps Greek, and their account takes it). Only a press sets it, never Accept-Language or an old
    // culture cookie, and it lasts half an hour. It holds nothing but "el" or "en", and it only ever changes the
    // account of whoever signs in on this browser next: the same choice they could make with the switch once signed in.
    public const string ChosenName = ".SecretariArt.LanguageChosen";

    public static void MarkChosen(HttpContext http, string language) =>
        http.Response.Cookies.Append(ChosenName, language, new CookieOptions
        {
            Path = "/", Expires = DateTimeOffset.UtcNow.AddMinutes(30), HttpOnly = true, Secure = http.Request.IsHttps,
            SameSite = SameSiteMode.Lax, IsEssential = true,
        });

    public static void ForgetChosen(HttpContext http)
    {
        if (http.Request.Cookies.ContainsKey(ChosenName))
        {
            http.Response.Cookies.Delete(ChosenName, new CookieOptions { Path = "/", Secure = http.Request.IsHttps, SameSite = SameSiteMode.Lax });
        }
    }

    // Signing in (any way: Sign in, a password reset, My account's refresh): the account's language becomes this
    // browser's, so Dimitra's phone and the school's office computer agree. An account that never chose leaves the
    // browser's language as it is. Except just after the switch was pressed while signed out: then that choice wins
    // and is saved on the account.
    public static async Task FromAccountAsync(CookieSignedInContext context)
    {
        // Greek off: there is only English, and no choice to bring back.
        if (!context.HttpContext.RequestServices.GetRequiredService<IOptions<LocalizationSettings>>().Value.Greek)
        {
            return;
        }
        if (context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier) is not string userId)
        {
            return;
        }
        var languages = context.HttpContext.RequestServices.GetRequiredService<ILanguageService>();
        if (context.HttpContext.Request.Cookies.TryGetValue(ChosenName, out string? chosen))
        {
            ForgetChosen(context.HttpContext);
            if (Languages.IsKnown(chosen))
            {
                await languages.SaveAsync(userId, chosen!);
                Append(context.HttpContext, chosen!);
                return;
            }
        }
        string? language = await languages.GetAsync(userId);
        if (Languages.IsKnown(language))
        {
            Append(context.HttpContext, language!);
        }
    }
}

// Accept-Language, by language rather than by exact culture: "el", "el-GR" and "el-CY" are all Greek, "en-US" and
// "en-AU" English. The first of the two in the browser's order (by quality) wins; a browser with neither gets the
// default (English, owner Q2 A).
public sealed class LanguageHeaderCultureProvider : RequestCultureProvider
{
    public override Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext httpContext)
    {
        var accepted = httpContext.Request.GetTypedHeaders().AcceptLanguage;
        // The first ten by preference: a browser lists a handful; a script's endless header isn't worth reading.
        foreach (var value in accepted.Where(v => v.Quality is not 0).OrderByDescending(v => v.Quality ?? 1).Take(10))
        {
            string language = (value.Value.Value ?? "").Split('-')[0].ToLowerInvariant();
            if (Languages.IsKnown(language))
            {
                string culture = Languages.Culture(language).Name;
                return Task.FromResult<ProviderCultureResult?>(new ProviderCultureResult(culture, culture));
            }
        }
        return NullProviderCultureResult;
    }
}
