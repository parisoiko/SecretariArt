using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecretariArt.Data;
using SecretariArt.Extensions;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// The account emails that carry a one-use link (email notifications step 9): a password reset, the confirmation of a
// new account's address, and "you already have an account" for an address that has one.
public enum AccountEmailKind
{
    PasswordReset,
    Confirmation,
    AlreadyRegistered
}

// One account email to send. Only the address typed on the form, never the link: the link (and its code) is made when
// the email is sent, so no live link waits anywhere. SiteUrl: the request's own address, for links only when
// Email:PublicUrl isn't set (Development). ReturnUrl: where to go after signing in (a /join/{code} link), local only.
// Language: the page's when it was asked for ("el" or "en", Greek step 2), taken there because the email is worded
// later, in the worker, with no request: used when the account has no language of its own.
public record AccountEmailRequest(AccountEmailKind Kind, string Email, string SiteUrl, string? ReturnUrl = null, string Language = Languages.English);

// Account emails leave after the page has answered (security check, step 1). Register and Forgot password answer the
// same whether or not the address has an account; sending inline would still give it away, because the answer would
// come back slower (or faster) when there's an email to build and send. So a page only puts the address here, the same
// for a known and an unknown one, and AccountEmailWorker does the rest in the background: looks the account up, decides
// which email (if any), makes the link and sends it.
// In memory, on purpose: never the database outbox (a live one-use link must not sit in a table), and never Task.Run
// (nobody would see it fail, it would have no scope and be cut off at shutdown). Bounded: a flood beyond Capacity is
// dropped, not queued without end. Whatever is waiting when the app stops is lost: the person asks for the link again.
// Also at most one email of each kind to one address every Gap (review, step 9): someone who types a stranger's address
// into Forgot password, Register or "Send the link again" again and again sends them one email, not hundreds, and
// can't fill the queue with them. Checked here, before queuing, where every address costs the page the same: the
// answer doesn't change. A real person asking twice within the gap still has the first email's link.
public class AccountEmailQueue(TimeProvider clock, ILogger<AccountEmailQueue> logger)
{
    public const int Capacity = 1000;
    public static readonly TimeSpan Gap = TimeSpan.FromMinutes(5);

    private readonly Channel<AccountEmailRequest> _channel = Channel.CreateBounded<AccountEmailRequest>(
        new BoundedChannelOptions(Capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

    // When each kind last went to each address (upper-cased, as Identity compares them). Old entries are cleared out as
    // it grows, so it holds at most what Gap lets through.
    private readonly ConcurrentDictionary<(AccountEmailKind Kind, string Address), DateTimeOffset> _lastQueued = new();

    private int _pending;
    private int _warnedAt;

    // Queued or being sent: the tests wait for it to come back to 0.
    public int Pending => Volatile.Read(ref _pending);

    // Never waits: an email within the gap, or one that finds the queue full, is dropped (logged, without the address),
    // and the page answers as always.
    public void Enqueue(AccountEmailRequest request)
    {
        DateTimeOffset now = clock.GetUtcNow();
        var key = (request.Kind, request.Email.Trim().ToUpperInvariant());
        bool due = true;
        _lastQueued.AddOrUpdate(key, now, (_, last) =>
        {
            due = now - last >= Gap;
            return due ? now : last;
        });
        if (!due)
        {
            logger.LogInformation("A {Kind} email to the same address was asked for again within {Minutes} minutes: not sent.", request.Kind, Gap.TotalMinutes);
            return;
        }
        if (_lastQueued.Count > Capacity * 10)
        {
            foreach (var old in _lastQueued.Where(e => now - e.Value >= Gap).ToList())
            {
                _lastQueued.TryRemove(old);
            }
        }

        int pending = Interlocked.Increment(ref _pending);
        if (!_channel.Writer.TryWrite(request))
        {
            Interlocked.Decrement(ref _pending);
            logger.LogWarning("The account email queue is full ({Capacity}): a {Kind} email was dropped.", Capacity, request.Kind);
        }
        else if (pending >= Capacity / 2 && Interlocked.Exchange(ref _warnedAt, pending) < Capacity / 2)
        {
            // Once each time it fills past half: emails are coming in faster than they leave.
            logger.LogWarning("The account email queue is half full ({Pending} of {Capacity}).", pending, Capacity);
        }
        else if (pending < Capacity / 4)
        {
            Volatile.Write(ref _warnedAt, 0);
        }
    }

    public IAsyncEnumerable<AccountEmailRequest> ReadAllAsync(CancellationToken cancellationToken) => _channel.Reader.ReadAllAsync(cancellationToken);

    public void Done() => Interlocked.Decrement(ref _pending);
}

// Reads the queue for as long as the app runs, one email at a time, each in its own scope (UserManager and the
// database are scoped). A failure is logged without the address and the next email goes on.
public class AccountEmailWorker(AccountEmailQueue queue, IServiceScopeFactory scopes, ILogger<AccountEmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (AccountEmailRequest request in queue.ReadAllAsync(stoppingToken))
            {
                try
                {
                    using IServiceScope scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<AccountEmailSender>().SendAsync(request, stoppingToken);
                }
                // Anything but the app stopping (a timeout from the mail server is an OperationCanceledException too,
                // and must not end the worker).
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "A {Kind} email couldn't be sent.", request.Kind);
                }
                finally
                {
                    queue.Done();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down: what's left in the queue is lost (see AccountEmailQueue).
        }
    }
}

// Builds and sends one account email (in the worker, after the page has answered). From "SecretariArt" with no
// Reply-To: these are the platform's emails, about the account, not a school's.
public class AccountEmailSender(
    UserManager<ApplicationUser> users, SecretariArtDbContext db, IEmailSender sender, EmailRenderer renderer,
    IOptions<EmailSettings> emailSettings, IOptions<AccountCleanupSettings> cleanup, TimeProvider clock)
{
    public async Task SendAsync(AccountEmailRequest request, CancellationToken cancellationToken = default)
    {
        // Nothing for an address without an account (Forgot password, Send the link again): the page said the same.
        if (await users.FindByEmailAsync(request.Email.Trim()) is not ApplicationUser user || string.IsNullOrEmpty(user.Email))
        {
            return;
        }
        // Already confirmed (asked twice, or confirmed in between): no confirmation to send, so no link made.
        if (request.Kind == AccountEmailKind.Confirmation && user.EmailConfirmed)
        {
            return;
        }
        // Every other email here carries a link to the account: note when, before the link is made, so the clean-up
        // of never-confirmed accounts (which skips an account sent one lately) can't take the account from under it.
        // If the account went a moment ago, the update finds no row and nothing is sent: nobody gets a dead link.
        if (!await StampLinkAsync(user, cancellationToken))
        {
            return;
        }
        string site = (emailSettings.Value.PublicUrl is { Length: > 0 } publicUrl ? publicUrl : request.SiteUrl).TrimEnd('/');
        string? returnUrl = LocalUrls.IsLocal(request.ReturnUrl) ? LocalUrls.OrHome(request.ReturnUrl) : null;

        // The account's own language when it has one (owner, Greek step 2 review), else the page's it was asked from.
        // Looked up here, after the page has answered, so the answer and its timing stay the same for every address.
        // A new account's confirmation follows its page either way: its saved language is that page's.
        string language = Languages.IsKnown(user.Language) ? user.Language! : request.Language;
        EmailContent content = request.Kind switch
        {
            AccountEmailKind.PasswordReset =>
                PasswordResetService.ResetEmail(user.EmailConfirmed ? user.FirstName : null, await ResetLinkAsync(user, site), language),
            AccountEmailKind.Confirmation =>
                ConfirmationEmail(await ConfirmLinkAsync(user, site, returnUrl), ForgotPasswordLink(site, user.Email), language, cleanup.Value.UnconfirmedDays),
            AccountEmailKind.AlreadyRegistered => user.EmailConfirmed
                ? AlreadyRegisteredEmail(user.FirstName, SignInLink(site, user.Email, returnUrl), await ResetLinkAsync(user, site), language)
                : NotYetConfirmedEmail(await NewStampThenResetLinkAsync(user, site), language),
            _ => throw new ArgumentOutOfRangeException(nameof(request)),
        };
        await sender.SendAsync(await renderer.RenderAsync(user.Email, content), cancellationToken);
    }

    // One conditional update on the account's row (the clean-up deletes by one conditional statement too, so the
    // database row decides which comes first). False: the account is gone.
    private async Task<bool> StampLinkAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        int stamped = await db.Users.Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.LastAccountLinkAt, now), cancellationToken);
        db.AsStored(user, u => u.LastAccountLinkAt = now);
        return stamped == 1;
    }

    private async Task<string> ResetLinkAsync(ApplicationUser user, string site)
    {
        string token = await users.GeneratePasswordResetTokenAsync(user);
        return $"{site}/account/reset-password?email={Uri.EscapeDataString(user.Email!)}&code={PasswordResetService.EncodeCode(token)}";
    }

    private async Task<string> ConfirmLinkAsync(ApplicationUser user, string site, string? returnUrl)
    {
        string token = await users.GenerateEmailConfirmationTokenAsync(user);
        string link = $"{site}/account/confirm-email?userId={Uri.EscapeDataString(user.Id)}&code={PasswordResetService.EncodeCode(token)}";
        return returnUrl == null ? link : $"{link}&returnUrl={Uri.EscapeDataString(returnUrl)}";
    }

    // An account started but never confirmed, registered again (review, step 9): whoever started it may not own the
    // address. A new security stamp first ends every confirmation link sent before, so only this email's link (which
    // sets a new password) can finish the account. Here in the background, so Register's answer takes no longer.
    private async Task<string> NewStampThenResetLinkAsync(ApplicationUser user, string site)
    {
        await users.UpdateSecurityStampAsync(user);
        return await ResetLinkAsync(user, site);
    }

    // The Forgot password page (no code): the way to an account whose password the person doesn't know.
    private static string ForgotPasswordLink(string site, string email) => $"{site}/account/forgot-password?email={Uri.EscapeDataString(email)}";

    private static string SignInLink(string site, string email, string? returnUrl) =>
        $"{site}/account/login?email={Uri.EscapeDataString(email)}" + (returnUrl == null ? "" : $"&returnUrl={Uri.EscapeDataString(returnUrl)}");

    // "Hello," without a name, here and in NotYetConfirmedEmail: until the address is confirmed, the name is only what
    // someone typed on a public form, and it would let anyone put words of their choosing ("Hello Win a prize at …")
    // into an email we send to a stranger's inbox.
    // forgotPasswordLink: confirming asks for the account's password (review, step 9), so the email says where to go
    // without it, for someone who didn't start this account or has forgotten what they chose.
    // language: "el" or "en" (Greek step 2); the words are EmailsText's Confirm.* keys.
    // removedAfterDays: Accounts:UnconfirmedDays, said to everyone who gets this email (it reveals nothing): an account
    // nobody confirms is removed after that many days (UnconfirmedAccountCleanup).
    public static EmailContent ConfirmationEmail(string link, string forgotPasswordLink, string language = Languages.English,
        int removedAfterDays = AccountCleanupSettings.DefaultUnconfirmedDays)
    {
        var words = new Words(language);
        return new()
        {
            Language = words.Language,
            Subject = words["Confirm.Subject"],
            Greeting = EmailContent.Greet(null, words.Language),
            Paragraphs = [words["Confirm.Text"]],
            Link = new EmailLink(words["Confirm.Lead"], words["Confirm.Button"], link),
            OtherLink = new EmailLink(words["Confirm.OtherLead"], words["Link.ChooseNewPassword"], forgotPasswordLink),
            After = [words.Plural("Confirm.RemovedAfter", removedAfterDays), words["Confirm.After"]],
            Why = words["Confirm.Why"],
        };
    }

    // Register, for an address that already has a confirmed account. Nothing was changed; the person most likely forgot
    // they had one, so: sign in, or choose a new password.
    public static EmailContent AlreadyRegisteredEmail(string firstName, string signInLink, string resetLink, string language = Languages.English)
    {
        var words = new Words(language);
        return new()
        {
            Language = words.Language,
            Subject = words["Already.Subject"],
            Greeting = EmailContent.Greet(firstName, words.Language),
            Paragraphs = [words["Already.Text"]],
            Link = new EmailLink(words["Already.Lead"], words["Already.Button"], signInLink),
            OtherLink = new EmailLink(words["Already.OtherLead"], words["Link.ChooseNewPassword"], resetLink),
            After = [words["Already.After"]],
            Why = words["Already.Why"],
        };
    }

    // Register, for an address whose account was started but never confirmed. Not a new confirmation link: whoever
    // started that account chose its password, and it may not have been this address's owner. Choosing a new password
    // with this link confirms the address (ResetPassword), and only the inbox's owner can open it.
    public static EmailContent NotYetConfirmedEmail(string resetLink, string language = Languages.English)
    {
        var words = new Words(language);
        return new()
        {
            Language = words.Language,
            Subject = words["Already.Subject"],
            Greeting = EmailContent.Greet(null, words.Language),
            Paragraphs = [words["NotYet.Text"]],
            Link = new EmailLink(words["NotYet.Lead"], words["NotYet.Button"], resetLink),
            After = [words["NotYet.After"]],
            Why = words["Already.Why"],
        };
    }

    // An account email's words (EmailsText) in one language, by key: words["Confirm.Subject"]. Anything but Greek is
    // English (a request from before the language was kept).
    internal readonly struct Words(string? language)
    {
        public string Language { get; } = language == Languages.Greek ? Languages.Greek : Languages.English;

        public string this[string key] => ResourceText.Get<EmailsText>(key, Languages.Culture(Language));

        public string Plural(string key, int count) => ResourceText.Plural<EmailsText>(key, count, Languages.Culture(Language));
    }
}
