using Microsoft.AspNetCore.Identity;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Extensions;

public static class AccountEndpoints
{
    // Sign-out has no page: the account menu posts here and the person lands on the sign-in page. A plain endpoint
    // (a "minimal API") rather than a component, since there's nothing to render. Replaces AccountController.Logout.
    public static void MapAccountEndpoints(this WebApplication app)
    {
        app.MapPost("/account/logout", async (SignInManager<ApplicationUser> signIn) =>
            {
                await signIn.SignOutAsync();
                return Results.LocalRedirect("/account/login");
            })
            // A bad or missing token gets 400 (Extensions/AntiforgeryEndpoints.cs).
            .RequireAntiforgeryToken()
            // Signing out someone who isn't signed in does nothing, as before.
            .AllowAnonymous();

        // The MVC page posted its password form to this address, so a refused change left it in the address bar (QA, A2).
        // Both forms now post to /account/profile; an old link or bookmark still lands on the page.
        app.MapGet("/account/profile/password", () => Results.LocalRedirect("/account/profile"));

        // The emails' "Email settings" link (QA E3). Signed out, the fallback policy sends the person to sign in with
        // ReturnUrl=/account/emails (a fragment never reaches the server, so it can't go in the ReturnUrl); signed in,
        // this lands on My account's Emails section, the fragment added here.
        app.MapGet(EmailLinks.SettingsPath, () => Results.LocalRedirect(EmailLinks.SettingsSection));
    }
}
