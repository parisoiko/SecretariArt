using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using SecretariArt.Models;

namespace SecretariArt.Services;

public interface IPasswordResetService
{
    // Emails a reset link if the address has an account; does nothing otherwise (the caller answers the same either
    // way, so the form can't be used to find out who has an account). siteBaseUrl is the request's own address
    // ("https://host/"), used only when Email:PublicUrl isn't set, which only Development allows.
    Task SendLinkAsync(string email, string siteBaseUrl);
}

public class PasswordResetService(
    UserManager<ApplicationUser> users, IEmailSender email, EmailRenderer renderer, IOptions<EmailSettings> emailSettings,
    ILogger<PasswordResetService> logger) : IPasswordResetService
{
    public async Task SendLinkAsync(string address, string siteBaseUrl)
    {
        if (await users.FindByEmailAsync(address.Trim()) is not ApplicationUser user)
        {
            return;
        }

        string token = await users.GeneratePasswordResetTokenAsync(user);
        string query = $"email={Uri.EscapeDataString(user.Email!)}&code={EncodeCode(token)}";
        // Links in emails point at the configured public address, not at whatever Host the request claimed (see
        // EmailSettings.PublicUrl); the request's own address only in Development, where it may be left empty.
        string baseUrl = emailSettings.Value.PublicUrl is { Length: > 0 } publicUrl ? publicUrl : siteBaseUrl;
        string link = $"{baseUrl.TrimEnd('/')}/account/reset-password?{query}";

        // A send that fails (a refused address, a server that's down) is logged, without the address, and the page
        // answers as for an unknown address: an error here would tell a stranger the address has an account.
        try
        {
            await email.SendAsync(await renderer.RenderAsync(user.Email!, ResetEmail(user.FirstName, link)));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "The password reset email couldn't be sent.");
        }
    }

    // Sent at once, never through the outbox: a live one-use link must not sit in a table.
    public static EmailContent ResetEmail(string firstName, string link) => new()
    {
        Subject = "Reset your SecretariArt password",
        Greeting = $"Hello {firstName},",
        Paragraphs = ["Someone (hopefully you) asked to reset the password of your SecretariArt account."],
        Link = new EmailLink("To choose a new password, open this link within two hours", "Choose a new password", link),
        After = ["If you didn't ask for this, ignore this email: your password stays as it is."],
        Why = "You get this email because someone asked for a new password for the SecretariArt account with this address.",
    };

    // The token, Base64Url-encoded so it survives the query string.
    public static string EncodeCode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    public static string DecodeCode(string code)
    {
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            return "";  // A mangled link: Identity reports it as an invalid token.
        }
    }
}
