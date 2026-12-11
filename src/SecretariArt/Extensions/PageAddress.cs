using Microsoft.AspNetCore.Diagnostics;

namespace SecretariArt.Extensions;

public static class PageAddress
{
    // The address in the browser's address bar, path and query: the skip link's target and where the language switch
    // comes back to. An error page is rendered for /error/404 while the address bar still shows what was asked for,
    // so it's the original address there.
    public static string Of(HttpContext http)
    {
        var reExecuted = http.Features.Get<IStatusCodeReExecuteFeature>();
        return reExecuted != null
            ? reExecuted.OriginalPathBase + reExecuted.OriginalPath + reExecuted.OriginalQueryString
            : http.Request.PathBase + http.Request.Path + http.Request.QueryString;
    }
}
