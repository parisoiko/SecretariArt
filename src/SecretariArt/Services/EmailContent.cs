using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using SecretariArt.Models;
using SecretariArt.Resources;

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
//   Forgotten your password? …:                   OtherLink.Lead, then its address (both parts)
//   https://…/account/reset-password?…
//
//   If you didn't ask for this, …                 After
//   --
//   You get this email because …                  Why
//   Sent by SecretariArt for Athens Drama School. School (who sent it; a school's own emails only)
//   Replies to this email go to the office at …   RepliesText (a school's own emails, step 8)
//   Turn off emails about class changes: https://…  TurnOff (only the kinds that can be turned off)
//   Email settings: https://…/account/emails       SettingsUrl
//
// Every value is text, never markup: names a school or person typed go in as they are and the layout encodes them.
public record EmailContent
{
    public required string Subject { get; init; }
    public required string Greeting { get; init; }
    public IReadOnlyList<string> Paragraphs { get; init; } = [];
    // Each paragraph's language where it differs from the email's (Languages, by index; null: the email's own). Only a
    // merged email has any: a change written before the person switched language keeps its words (QA L11), and the
    // HTML part marks it with lang, so a screen reader reads it in the right voice.
    public IReadOnlyList<string?> ParagraphLanguages { get; init; } = [];

    public string? ParagraphLanguage(int index) => index < ParagraphLanguages.Count ? ParagraphLanguages[index] : null;

    // The one thing to open, when there is one. Its address is always built from Email:PublicUrl by the caller.
    public EmailLink? Link { get; init; }
    // A second, smaller one under it (step 9: "Forgotten your password? …" under "Sign in"), as a plain link with its
    // address written out, not a second button: one thing to press, the other there if needed.
    public EmailLink? OtherLink { get; init; }
    public IReadOnlyList<string> After { get; init; } = [];

    // The footer: why this person got the email ("You get this email because you were a student at Athens Drama
    // School.") and the school it comes from, if any.
    public required string Why { get; init; }
    public string? School { get; init; }

    // The language its fixed words are in ("el" or "en", Languages): the footer's lines and "Or open this address"
    // (Greek step 2). The caller words the rest in the same language. Stored with the outbox row, so an email made
    // in one language is sent in it; rows from before carry none and stay English.
    public string Language { get; init; } = Languages.English;

    [JsonIgnore]
    public CultureInfo Culture => Languages.Culture(Language);

    private string Word(string key, params object?[] args) => ResourceText.Format<EmailsText>(key, Culture, args);

    // Step 8 (owner, Q4 A): the school sends it. Its sender is then "Athens Drama School via SecretariArt"
    // (EmailMime.SchoolSender), replies go to the school's office email when it has one (Reply-To), and the footer
    // says where replies go. False for account emails (a password reset) and for the platform's own decisions (an
    // organisation request approved or turned down): those come from "SecretariArt", with no Reply-To.
    // NotificationService sets both from the school's row, so every notification email of one school agrees.
    public bool FromSchool { get; init; }
    public string? OfficeEmail { get; init; }

    // The reply line's own words, for an email with no Reply-To (NotificationEmail.RepliesNote).
    public string? RepliesNote { get; init; }

    // Where replies go, under "Sent by …" (both parts): to the office, or nowhere anyone reads.
    public string? RepliesText => !FromSchool || School == null ? null
        : RepliesNote != null ? RepliesNote
        : OfficeEmail != null ? Word("Footer.RepliesTo", OfficeEmail)
        : Word("Footer.RepliesNotRead", School);

    // Reply-To: the office email, on a school's own emails only.
    public string? ReplyTo => FromSchool ? OfficeEmail : null;

    // Step 5: the person's email settings (My account) and, on the kinds they can turn off, the link that turns off
    // this kind. Notification emails only (NotificationService adds them); none without an address for the site.
    // An email with TurnOff also carries the one-click List-Unsubscribe headers (EmailRenderer).
    public string? SettingsUrl { get; init; }
    public EmailTurnOff? TurnOff { get; init; }

    // "for {School}" only on a school's own emails: the platform's decisions about an organisation request come from
    // SecretariArt itself (a turned-down organisation never existed on the site), like the account emails.
    public string SentBy => !FromSchool || School == null ? Word("Footer.SentBy") : Word("Footer.SentByFor", School);

    // "Turn off emails about class changes" (the footer's link, both parts).
    public string? TurnOffText => TurnOff == null ? null : Word("Footer.TurnOff", TurnOff.Topic);

    // The settings link's words: beside "Turn off …" a short "Email settings"; alone (an email that can't be turned
    // off) it says what it's for.
    public string SettingsText => TurnOff == null ? Word("Footer.ManageSettings") : Word("Footer.Settings");

    // Under the button, before its address written out (the HTML part).
    public string OpenAddressText => Word("Footer.OpenAddress");

    // "Hello Maria," in English; Greek emails open "Γεια σας," with no name (owner, Q5 A: Greek needs the name in the
    // vocative, which can't be made reliably from what was typed). No name either for an account whose address isn't
    // confirmed yet (the name is only what someone typed on a public form).
    public static string Greet(string? firstName, string language) =>
        language == Languages.Greek || string.IsNullOrEmpty(firstName)
            ? ResourceText.Get<EmailsText>("Greeting.Plain", Languages.Culture(language))
            : ResourceText.Format<EmailsText>("Greeting.Name", Languages.Culture(language), firstName);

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
        if (OtherLink != null)
        {
            blocks.Add($"{OtherLink.Lead}:\n{OtherLink.Url}");
        }
        blocks.AddRange(After);

        var text = new StringBuilder(string.Join("\n\n", blocks));
        text.Append("\n\n-- \n").Append(Why).Append('\n').Append(SentBy).Append('\n');
        if (RepliesText != null)
        {
            text.Append(RepliesText).Append('\n');
        }
        if (TurnOff != null)
        {
            text.Append(TurnOffText).Append(": ").Append(TurnOff.PageUrl).Append('\n');
        }
        if (SettingsUrl != null)
        {
            text.Append(SettingsText).Append(": ").Append(SettingsUrl).Append('\n');
        }
        return text.ToString();
    }
}

// The footer's "turn off these emails" (email notifications step 5). Topic: what they're about ("class changes").
// PageUrl: the confirmation page the footer's link opens (opening it never changes anything: mail scanners open links).
// OneClickUrl: where a mail program posts the one-click unsubscribe (RFC 8058, the List-Unsubscribe header).
// Key: the setting's (EmailSetting.Key), so emails about the same kind of thing are known as such whatever language
// their Topic is in (Greek milestone). Rows queued before it was kept have none: their English Topic names it.
public record EmailTurnOff(string Topic, string PageUrl, string OneClickUrl, string? Key = null)
{
    public string SettingKey => Key
        ?? NotificationEmails.Settings.Select(s => s.Setting).FirstOrDefault(s => s.Words(Languages.EnglishCulture).Topic == Topic)?.Key
        ?? Topic;
}

// Lead: the sentence before it, the same in both parts ("To choose a new password, open this link within two hours").
// Label: the button's words in the HTML part ("Choose a new password"); the text part shows the address instead.
public record EmailLink(string Lead, string Label, string Url);
