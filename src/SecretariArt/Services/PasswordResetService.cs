using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace SecretariArt.Services;

public interface IPasswordResetService
{
    // Emails a reset link if the address has an account; does nothing otherwise (the caller answers the same either
    // way, so the form can't be used to find out who has an account). siteBaseUrl is the request's own address
    // ("https://host/"), used only when Email:PublicUrl isn't set, which only Development allows.
    Task SendLinkAsync(string email, string siteBaseUrl);
}

// Step 9: the email leaves after the page has answered, from AccountEmailQueue. The page does the same work for every
// address (nothing is looked up here), so how long it takes to answer can't tell whether the address has an account.
// The account is looked up, the link made and the email sent by AccountEmailSender, in the background.
public class PasswordResetService(AccountEmailQueue queue) : IPasswordResetService
{
    public Task SendLinkAsync(string address, string siteBaseUrl)
    {
        queue.Enqueue(new AccountEmailRequest(AccountEmailKind.PasswordReset, address.Trim(), siteBaseUrl));
        return Task.CompletedTask;
    }

    // Sent from the in-memory queue, never through the outbox: a live one-use link must not sit in a table.
    // firstName: null for an account whose address isn't confirmed yet (the name is only what someone typed; see
    // AccountEmailSender.ConfirmationEmail).
    public static EmailContent ResetEmail(string? firstName, string link) => new()
    {
        Subject = "Reset your SecretariArt password",
        Greeting = firstName is { Length: > 0 } ? $"Hello {firstName}," : "Hello,",
        Paragraphs = ["Someone (hopefully you) asked to reset the password of your SecretariArt account."],
        Link = new EmailLink("To choose a new password, open this link within two hours", "Choose a new password", link),
        After = ["If you didn't ask for this, ignore this email: your password stays as it is."],
        Why = "You get this email because someone asked for a new password for the SecretariArt account with this address.",
    };

    // The token, Base64Url-encoded so it survives the query string (reset and confirmation links).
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
