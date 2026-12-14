using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using SecretariArt.Models;

namespace SecretariArt.Services;

public interface IPasswordResetService
{
    // Emails a reset link if the address has an account; does nothing otherwise (the caller answers the same either
    // way, so the form can't be used to find out who has an account). siteBaseUrl is the request's own address
    // ("https://host/"), used only when Email:PublicUrl isn't set, which only Development allows. language: the page's
    // ("el" or "en"), for the email (Greek step 2).
    Task SendLinkAsync(string email, string siteBaseUrl, string language = Languages.English);
}

// Step 9: the email leaves after the page has answered, from AccountEmailQueue. The page does the same work for every
// address (nothing is looked up here), so how long it takes to answer can't tell whether the address has an account.
// The account is looked up, the link made and the email sent by AccountEmailSender, in the background.
public class PasswordResetService(AccountEmailQueue queue) : IPasswordResetService
{
    public Task SendLinkAsync(string address, string siteBaseUrl, string language = Languages.English)
    {
        queue.Enqueue(new AccountEmailRequest(AccountEmailKind.PasswordReset, address.Trim(), siteBaseUrl, Language: language));
        return Task.CompletedTask;
    }

    // Sent from the in-memory queue, never through the outbox: a live one-use link must not sit in a table.
    // firstName: null for an account whose address isn't confirmed yet (the name is only what someone typed; see
    // AccountEmailSender.ConfirmationEmail).
    public static EmailContent ResetEmail(string? firstName, string link, string language = Languages.English)
    {
        var words = new AccountEmailSender.Words(language);
        return new()
        {
            Language = words.Language,
            Subject = words["Reset.Subject"],
            Greeting = EmailContent.Greet(firstName, words.Language),
            Paragraphs = [words["Reset.Text"]],
            Link = new EmailLink(words["Reset.Lead"], words["Link.ChooseNewPassword"], link),
            After = [words["Reset.After"]],
            Why = words["Reset.Why"],
        };
    }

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
