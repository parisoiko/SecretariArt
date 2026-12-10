using System.Text;

namespace SecretariArt.Services;

// What one email says, as plain data (email notifications step 3). EmailRenderer turns it into both parts of the
// message: the HTML part through the EmailLayout component, the plain-text part through PlainText() below. Both read
// the same fields, so the two parts can't say different things, and a later Greek version has one place to translate.
//
//   Hello Maria,                                  Greeting
//
//   You're no longer a student at Athens …        Paragraphs (one block each)
//
//   What you still owe there is on My payments:   Link.Lead, then the button (HTML) or the address (text)
//   https://…/payments
//
//   If you didn't ask for this, …                 After
//   --
//   You get this email because …                  Why
//   Sent by SecretariArt for Athens Drama School. School (who sent it)
//
// Every value is text, never markup: names a school or person typed go in as they are and the layout encodes them.
public record EmailContent
{
    public required string Subject { get; init; }
    public required string Greeting { get; init; }
    public IReadOnlyList<string> Paragraphs { get; init; } = [];
    // The one thing to open, when there is one. Its address is always built from Email:PublicUrl by the caller.
    public EmailLink? Link { get; init; }
    public IReadOnlyList<string> After { get; init; } = [];

    // The footer: why this person got the email ("You get this email because you were a student at Athens Drama
    // School.") and the school it comes from, if any. Step 5 adds the email settings / turn off link and step 8 the
    // office's reply line below these; both go in the footer of PlainText() and EmailLayout alike.
    public required string Why { get; init; }
    public string? School { get; init; }

    public string SentBy => School == null ? "Sent by SecretariArt." : $"Sent by SecretariArt for {School}.";

    // The plain-text part. "-- " (with its space) is the usual signature line: mail programs show what follows as the
    // footer. Lines are \n; MimeKit writes them as the message needs.
    public string PlainText()
    {
        var blocks = new List<string> { Greeting };
        blocks.AddRange(Paragraphs);
        if (Link != null)
        {
            blocks.Add($"{Link.Lead}:\n{Link.Url}");
        }
        blocks.AddRange(After);

        var text = new StringBuilder(string.Join("\n\n", blocks));
        text.Append("\n\n-- \n").Append(Why).Append('\n').Append(SentBy).Append('\n');
        return text.ToString();
    }
}

// Lead: the sentence before it, the same in both parts ("To choose a new password, open this link within two hours").
// Label: the button's words in the HTML part ("Choose a new password"); the text part shows the address instead.
public record EmailLink(string Lead, string Label, string Url);
