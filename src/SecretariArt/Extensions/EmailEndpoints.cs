using SecretariArt.Services;

namespace SecretariArt.Extensions;

public static class EmailEndpoints
{
    // Email notifications step 5: the one-click unsubscribe (RFC 8058). An email that can be turned off carries
    //   List-Unsubscribe: <https://…/emails/turn-off/one-click?token=…>
    //   List-Unsubscribe-Post: List-Unsubscribe=One-Click
    // and the mail program's own "Unsubscribe" button posts "List-Unsubscribe=One-Click" here, from the mail
    // provider's servers: no cookie, no page, so no antiforgery token.
    //
    // Why that's safe without antiforgery: antiforgery stops another site from using the visitor's own sign-in (their
    // cookie) to act as them. This endpoint never looks at who is signed in: it is anonymous, ignores the cookie, and
    // acts only on the person and kind its token names. The token is encrypted and signed (EmailTurnOffTokens, Data
    // Protection with its own purpose), so it can't be made, changed or guessed; only someone holding the email (or
    // the link from it) can use it, and all it can do is turn off that one kind of optional email for that one
    // person, which they can turn back on in My account. Payment reminders and other emails that can't be turned off
    // are refused whatever the token says. Rate-limited per address (TurnOffEmails).
    public static void MapEmailEndpoints(this WebApplication app)
    {
        app.MapPost(EmailLinks.OneClickPath, async (string? token, IEmailPreferenceService preferences) =>
                (await preferences.TurnOffAsync(token)).Succeeded
                    ? Results.Text("Done: you won't get these emails any more.")
                    : Results.BadRequest())
            .AllowAnonymous()
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicies.TurnOffEmails);

        // A mail program that only knows the older List-Unsubscribe (RFC 2369) opens the address in a browser instead:
        // it gets the turn-off page, which asks before changing anything.
        app.MapGet(EmailLinks.OneClickPath, (string? token) =>
                Results.LocalRedirect($"{EmailLinks.TurnOffPath}?token={Uri.EscapeDataString(token ?? "")}"))
            .AllowAnonymous();
    }
}
