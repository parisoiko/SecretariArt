using Microsoft.AspNetCore.Antiforgery;

namespace SecretariArt.Extensions;

public static class AntiforgeryEndpoints
{
    // For an endpoint that answers a form post (sign-out, approve). UseAntiforgery checks the token of any endpoint
    // marked as needing one, but only Blazor pages and form binding act on the result by themselves; a plain endpoint
    // must refuse a bad or missing token on its own. The marker and the refusal come together here, so an endpoint
    // can't have one without the other.
    public static RouteHandlerBuilder RequireAntiforgeryToken(this RouteHandlerBuilder endpoint) =>
        endpoint
            .WithMetadata(new RequireAntiforgeryTokenAttribute())
            .AddEndpointFilter(async (context, next) =>
                context.HttpContext.Features.Get<IAntiforgeryValidationFeature>() is { IsValid: true }
                    ? await next(context)
                    : Results.BadRequest());
}
