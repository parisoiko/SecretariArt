namespace SecretariArt.Extensions;

// Browser-side defences on every response: what a page may load (Content-Security-Policy), no framing by other
// sites (clickjacking), no MIME sniffing, and no full URLs (an invite link carries its code) in Referer headers.
public static class SecurityHeaders
{
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app, IWebHostEnvironment environment)
    {
        // Hot reload in Development talks to the IDE over a local WebSocket.
        string connect = environment.IsDevelopment() ? "'self' ws://localhost:* wss://localhost:*" : "'self'";

        return app.Use(async (context, next) =>
        {
            // Just before the response starts: the exception handler clears headers set any earlier.
            context.Response.OnStarting(() =>
            {
                IHeaderDictionary headers = context.Response.Headers;
                headers.ContentSecurityPolicy =
                    "default-src 'self'; " +
                    // Scripts only from files: ours (site.js, Blazor's) and Bootstrap's. No page has an inline script since
                    // step 15b, so the nonce they needed went in step 17; an injected <script> block can't run.
                    // 'wasm-unsafe-eval' (step 19): lets the browser compile WebAssembly (the .NET runtime for the
                    // WebAssembly islands). It allows nothing for JavaScript: eval() and inline scripts stay refused.
                    "script-src 'self' 'wasm-unsafe-eval' https://cdn.jsdelivr.net; " +
                    // style="" attributes (week grid positions) need 'unsafe-inline'; styles can't run code.
                    "style-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net https://fonts.googleapis.com; " +
                    "font-src 'self' https://cdn.jsdelivr.net https://fonts.gstatic.com; " +
                    "img-src 'self' data:; " +
                    $"connect-src {connect}; " +
                    "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
                headers.XFrameOptions = "DENY";  // for browsers without frame-ancestors
                headers.XContentTypeOptions = "nosniff";
                // Unless the response chose a stricter one (a calendar link: no-referrer, as its address is its key).
                headers.TryAdd("Referrer-Policy", "same-origin");
                headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
                return Task.CompletedTask;
            });
            await next();
        });
    }
}
