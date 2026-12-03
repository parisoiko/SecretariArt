using Microsoft.AspNetCore.Diagnostics;
using SecretariArt.Components.Layout;

namespace SecretariArt.Extensions;

public static class ErrorPageExtensions
{
    // Friendly pages for 403/404/429/500 instead of an empty response: the failed request is run again for
    // /error/{code} (Components/Pages/Error.razor).
    public static WebApplication UseSecretariArtErrorPages(this WebApplication app)
    {
        // A fresh set of request services for the run again: a Blazor page can only be rendered once per scope (its
        // NavigationManager is set up once), and the failed request may have been a Blazor page too.
        app.UseStatusCodePagesWithReExecute("/error/{0}", createScopeForStatusCodePages: true);

        // The request run again keeps its method, often a POST (a sign-in refused by a rate limit). A Blazor page
        // only accepts a POST that names one of its forms, so error pages are always shown as a GET.
        app.Use((context, next) =>
        {
            if (context.Features.Get<IStatusCodeReExecuteFeature>() != null ||
                context.Features.Get<IExceptionHandlerPathFeature>() != null)
            {
                context.Request.Method = HttpMethods.Get;
            }
            return next(context);
        });
        return app;
    }

    // When the status-code middleware runs a request again for /error/{code} (404, 403, 429…), Blazor (.NET 10) doesn't
    // wait for components' async work: it sends the page once the synchronous part has rendered. MainNav then showed
    // no sections and no bell, and its queries ran on after the request had ended, on a DbContext already disposed
    // ("The connection is closed"). So for error pages its data is loaded here, before rendering, and MainNav takes it
    // without awaiting. A direct visit to /error/404 renders twice (Blazor hands a 404 to the status-code middleware,
    // which runs it again), and this covers both. The 500 page (the exception handler) is waited for as usual.
    // After authentication (a direct visit is signed in only from there) and the rate limiter (a refused request costs
    // no query).
    public static WebApplication UseErrorPageNavigation(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/error") &&
                context.Features.Get<IExceptionHandlerPathFeature>() == null &&
                context.User.Identity?.IsAuthenticated == true)
            {
                // The "too many attempts" page answers a flood: it costs no query, and its navigation has Home only.
                if (context.Features.Get<IStatusCodeReExecuteFeature>()?.OriginalStatusCode == StatusCodes.Status429TooManyRequests)
                {
                    context.Items[MainNavData.ItemKey] = MainNavData.Nothing;
                    await next(context);
                    return;
                }
                try
                {
                    context.Items[MainNavData.ItemKey] = await MainNavData.LoadAsync(context.RequestServices, context.User, countUnread: true);
                }
                catch (Exception exception)
                {
                    // The error page must still show: without the database, the navigation has Home only.
                    context.RequestServices.GetRequiredService<ILogger<MainNavData>>()
                        .LogWarning(exception, "Couldn't load the navigation for an error page.");
                    context.Items[MainNavData.ItemKey] = MainNavData.Nothing;
                }
            }
            await next(context);
        });
        return app;
    }
}
