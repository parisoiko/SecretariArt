using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using SecretariArt.Components.Email;

namespace SecretariArt.Services;

// Turns what an email says (EmailContent) into the message both parts go in: the HTML part from the EmailLayout
// component, rendered outside any request with Blazor's HtmlRenderer (so Razor encodes every name a school or person
// typed, as it does on the pages), and the plain-text part from the same content. Singleton: each render has its own
// HtmlRenderer.
public class EmailRenderer(ILoggerFactory loggers)
{
    // The renderer's own services, not the app's: the layout needs none, and HtmlRenderer takes its encoder from here.
    // The default encoder writes every Greek letter as &#x…; (the HTML grows several times over and nobody can read a
    // name in the saved .eml); this one lets all letters through as they are and still encodes <, >, & and quotes.
    // The app's own encoder (the pages) stays as it is.
    private static readonly IServiceProvider Services = new ServiceCollection()
        .AddSingleton(HtmlEncoder.Create(UnicodeRanges.All))
        .BuildServiceProvider();

    public async Task<EmailMessage> RenderAsync(string to, EmailContent content)
    {
        await using var renderer = new HtmlRenderer(Services, loggers);
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(EmailLayout.Content)] = content });
            HtmlRootComponent root = await renderer.RenderComponentAsync<EmailLayout>(parameters);
            return root.ToHtmlString();
        });
        return new EmailMessage(to, content.Subject, content.PlainText())
        {
            HtmlBody = html,
            Headers = Headers(content),
            // Step 8: a school's emails come from "{School} via SecretariArt" (in the email's language, Greek step 7)
            // and answers go to its office; anything else keeps the configured sender (Email:From, "SecretariArt")
            // and has no Reply-To.
            FromName = content.FromSchool && content.School != null ? EmailMime.SchoolSender(content.School, content.Culture) : null,
            ReplyTo = content.ReplyTo,
        };
    }

    // An email that can be turned off says so in its headers too (RFC 2369 and RFC 8058): mail programs then show
    // their own "Unsubscribe" button, which posts "List-Unsubscribe=One-Click" to the address, with no page and no
    // cookie (the one-click endpoint trusts only the signed token in it). Gmail and Yahoo expect both from anyone who
    // sends a lot of mail. Emails that can't be turned off carry neither.
    public static IReadOnlyDictionary<string, string>? Headers(EmailContent content) => content.TurnOff is { } turnOff
        ? new Dictionary<string, string>
        {
            ["List-Unsubscribe"] = $"<{turnOff.OneClickUrl}>",
            ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
        }
        : null;
}
