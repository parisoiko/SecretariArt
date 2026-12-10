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
        return new EmailMessage(to, content.Subject, content.PlainText()) { HtmlBody = html };
    }
}
