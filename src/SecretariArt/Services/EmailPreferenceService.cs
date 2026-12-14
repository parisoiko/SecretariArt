using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.ViewModels;

namespace SecretariArt.Services;

// What a turn-off link names: whose emails, and which kind (email notifications step 5).
public record TurnOffLink(string UserId, NotificationKind Kind, EmailSetting Setting, bool AlreadyOff);

// Email notifications step 5 (owner, Q3 A): which emails a person gets. Class emails and receipts can be turned off;
// payment reminders, new charges and account and membership emails can't (NotificationEmails.CanTurnOff). One list per
// person for all their schools. The bell keeps everything whatever they choose.
public interface IEmailPreferenceService
{
    // The kinds this person turned off (only kinds that can be).
    Task<IReadOnlySet<NotificationKind>> TurnedOffAsync(string userId);

    // The kinds My account offers this person a box for: every kind that can be turned off, except "Groups you teach"
    // for someone who teaches nowhere (unless they turned it off, so they can turn it back on).
    Task<IReadOnlyList<NotificationKind>> ChoicesAsync(string userId);

    // My account's form: receive holds the names of the kinds they ticked (NotificationKind names, as posted). Every
    // kind the form offers them (ChoicesAsync) that isn't there is turned off; a kind it doesn't offer keeps what's
    // stored; a kind that can't be turned off stays on whether it
    // is there or not. A name that isn't an emailed kind is refused (a crafted post).
    Task<ServiceResult> SaveAsync(string userId, IReadOnlyCollection<string> receive);

    // What the link in an email's footer names, if its token is ours, for this purpose, for a kind that can be turned
    // off and an account that still exists. Reads only: opening the link changes nothing (mail scanners open links).
    Task<TurnOffLink?> ReadLinkAsync(string? token);

    // Turns off what the token names, for the person it names, whoever is (or isn't) signed in.
    Task<ServiceResult> TurnOffAsync(string? token);
}

public class EmailPreferenceService(SecretariArtDbContext db, TimeProvider clock, EmailTurnOffTokens tokens, IStringLocalizer<AccountText> text) : IEmailPreferenceService
{

    public async Task<IReadOnlySet<NotificationKind>> TurnedOffAsync(string userId) =>
        (await db.EmailPreferences.AsNoTracking().Where(p => p.UserId == userId).Select(p => p.Kind).ToListAsync())
            .Where(NotificationEmails.CanTurnOff).ToHashSet();

    public async Task<IReadOnlyList<NotificationKind>> ChoicesAsync(string userId)
    {
        bool teaches = await db.Memberships.Approved(MembershipRole.Teacher).AnyAsync(m => m.UserId == userId);
        IReadOnlySet<NotificationKind> off = teaches ? new HashSet<NotificationKind>() : await TurnedOffAsync(userId);
        return NotificationEmails.Settings
            .Where(s => s.Setting.CanTurnOff && (teaches || s.Kind != NotificationKind.TeachingChanged || off.Contains(s.Kind)))
            .Select(s => s.Kind).ToList();
    }

    public async Task<ServiceResult> SaveAsync(string userId, IReadOnlyCollection<string> receive)
    {
        var wanted = new HashSet<NotificationKind>();
        foreach (string name in receive)
        {
            if (NotificationEmails.Named(name) is not NotificationKind kind)
            {
                return ServiceResult.Fail(Messages.ChooseAnOption, nameof(EmailSettingsViewModel.Receive));
            }
            wanted.Add(kind);
        }
        // The boxes on the form decide their kinds; a kind without a box (Groups you teach, for someone who teaches
        // nowhere) stays as stored, so a post can't turn it off by leaving it out.
        IReadOnlyList<NotificationKind> offered = await ChoicesAsync(userId);
        HashSet<NotificationKind> off = offered.Where(k => !wanted.Contains(k))
            .Concat((await TurnedOffAsync(userId)).Where(k => !offered.Contains(k))).ToHashSet();

        await SetAsync(userId, off, replace: true);
        return ServiceResult.Ok(text["Emails.Saved"]);
    }

    public async Task<TurnOffLink?> ReadLinkAsync(string? token)
    {
        if (tokens.Read(token) is not (string userId, NotificationKind kind) || !NotificationEmails.CanTurnOff(kind)
            || !await db.Users.AnyAsync(u => u.Id == userId))
        {
            return null;
        }
        bool off = await db.EmailPreferences.AnyAsync(p => p.UserId == userId && p.Kind == kind);
        return new TurnOffLink(userId, kind, NotificationEmails.For(kind)!.Setting, off);
    }

    public async Task<ServiceResult> TurnOffAsync(string? token)
    {
        if (await ReadLinkAsync(token) is not TurnOffLink link)
        {
            return ServiceResult.Fail(text["TurnOff.Refused"]);
        }
        if (!link.AlreadyOff)
        {
            await SetAsync(link.UserId, new HashSet<NotificationKind> { link.Kind }, replace: false);
        }
        // In the reader's language (the one-click endpoint shows no words; the page says it itself).
        return ServiceResult.Ok(text["TurnOff.Done", link.Setting.Words(System.Globalization.CultureInfo.CurrentUICulture).Topic]);
    }

    // Stores `off` for the person: with replace, exactly those kinds (others turned back on); without, adds them.
    // Two saves at once (a double click, a mail program posting the one-click link twice) can both try to add the same
    // row: the loser's insert breaks the key, and it starts again from what the winner stored.
    private async Task SetAsync(string userId, IReadOnlySet<NotificationKind> off, bool replace)
    {
        for (int attempt = 1; ; attempt++)
        {
            List<EmailPreference> stored = await db.EmailPreferences.Where(p => p.UserId == userId).ToListAsync();
            if (replace)
            {
                db.EmailPreferences.RemoveRange(stored.Where(p => !off.Contains(p.Kind)));
            }
            DateTime now = clock.GetUtcNow().UtcDateTime;
            foreach (NotificationKind kind in off.Where(k => stored.All(p => p.Kind != k)))
            {
                db.EmailPreferences.Add(new EmailPreference { UserId = userId, Kind = kind, TurnedOffAt = now });
            }
            try
            {
                await db.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException) when (attempt < 3)
            {
                // Forget only this attempt's preference rows (the context may be tracking other things for the
                // page), then read again what the other save stored.
                foreach (var entry in db.ChangeTracker.Entries<EmailPreference>().ToList())
                {
                    entry.State = EntityState.Detached;
                }
            }
        }
    }
}

// The token in a turn-off link: the person's id and the kind, encrypted and signed with ASP.NET Core Data Protection
// (as the sign-in cookie and the flash messages are), so nobody can make one for someone else or for another kind,
// and a token made for another purpose (a flash cookie, a password reset) isn't one. It names no email address.
// No expiry: a link in an email from last year must still work (RFC 8058 asks that it keeps working), and what it can
// do is small and undone on My account. Old links stop working only if the keys are lost (DataProtection:KeysDirectory
// keeps them on a volume in a container).
public class EmailTurnOffTokens(IDataProtectionProvider protection)
{
    private readonly IDataProtector protector = protection.CreateProtector("SecretariArt.EmailTurnOff.v1");

    public string Create(string userId, NotificationKind kind) => protector.Protect($"{userId}\n{kind}");

    // Null for anything that isn't a token of ours for this purpose, unchanged.
    public (string UserId, NotificationKind Kind)? Read(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 1000)
        {
            return null;
        }
        string payload;
        try
        {
            payload = protector.Unprotect(token);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return null;
        }
        return payload.Split('\n') is [string userId, string kindName] && userId.Length > 0
               && Enum.GetValues<NotificationKind>().FirstOrDefault(k => k.ToString() == kindName) is var kind && kind.ToString() == kindName
            ? (userId, kind)
            : null;
    }
}

// The addresses the email footer links to (step 5).
public static class EmailLinks
{
    // My account's Emails section. An address without a fragment (QA E3): a link opened while signed out goes through
    // sign-in, and the browser never sends "#emails", so the ReturnUrl lost it. /account/emails redirects to the
    // section (AccountEndpoints) after sign-in instead.
    public const string SettingsPath = "/account/emails";

    // Where it sends you, and what emails queued or sent before the fix still link to (they still open My account).
    public const string SettingsSection = "/account/profile#emails";

    // The turn-off page (GET shows, the page's button turns off) and the one-click address mail programs post to.
    public const string TurnOffPath = "/emails/turn-off";
    public const string OneClickPath = "/emails/turn-off/one-click";

    public static string TurnOff(string siteUrl, string token) => $"{siteUrl.TrimEnd('/')}{TurnOffPath}?token={Uri.EscapeDataString(token)}";

    public static string OneClick(string siteUrl, string token) => $"{siteUrl.TrimEnd('/')}{OneClickPath}?token={Uri.EscapeDataString(token)}";
}
