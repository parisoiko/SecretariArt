using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using SecretariArt.Extensions;
using SecretariArt.Models;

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
public record AccountEmailRequest(AccountEmailKind Kind, string Email, string SiteUrl, string? ReturnUrl = null);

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
    UserManager<ApplicationUser> users, IEmailSender sender, EmailRenderer renderer, IOptions<EmailSettings> emailSettings)
{
    public async Task SendAsync(AccountEmailRequest request, CancellationToken cancellationToken = default)
    {
        // Nothing for an address without an account (Forgot password, Send the link again): the page said the same.
        if (await users.FindByEmailAsync(request.Email.Trim()) is not ApplicationUser user || string.IsNullOrEmpty(user.Email))
        {
            return;
        }
        string site = (emailSettings.Value.PublicUrl is { Length: > 0 } publicUrl ? publicUrl : request.SiteUrl).TrimEnd('/');
        string? returnUrl = LocalUrls.IsLocal(request.ReturnUrl) ? LocalUrls.OrHome(request.ReturnUrl) : null;

        EmailContent? content = request.Kind switch
        {
            AccountEmailKind.PasswordReset =>
                PasswordResetService.ResetEmail(user.EmailConfirmed ? user.FirstName : null, await ResetLinkAsync(user, site)),
            // Already confirmed (asked twice, or confirmed in between): nothing to send.
            AccountEmailKind.Confirmation when !user.EmailConfirmed =>
                ConfirmationEmail(await ConfirmLinkAsync(user, site, returnUrl), ForgotPasswordLink(site, user.Email)),
            AccountEmailKind.Confirmation => null,
            AccountEmailKind.AlreadyRegistered => user.EmailConfirmed
                ? AlreadyRegisteredEmail(user.FirstName, SignInLink(site, user.Email, returnUrl), await ResetLinkAsync(user, site))
                : NotYetConfirmedEmail(await NewStampThenResetLinkAsync(user, site)),
            _ => throw new ArgumentOutOfRangeException(nameof(request)),
        };
        if (content != null)
        {
            await sender.SendAsync(await renderer.RenderAsync(user.Email, content), cancellationToken);
        }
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
    public static EmailContent ConfirmationEmail(string link, string forgotPasswordLink) => new()
    {
        Subject = "Confirm your email address for SecretariArt",
        Greeting = "Hello,",
        Paragraphs = ["Thank you for creating a SecretariArt account. One last step: confirm that this email address is yours."],
        Link = new EmailLink("To confirm it, open this link within 24 hours and enter the password you chose", "Confirm my email address", link),
        OtherLink = new EmailLink("Didn't create this account, or don't know the password? Choose a new one here", "Choose a new password", forgotPasswordLink),
        After = ["If you didn't create an account and don't want one, ignore this email: without the link, nothing happens."],
        Why = "You get this email because someone created a SecretariArt account with this address.",
    };

    // Register, for an address that already has a confirmed account. Nothing was changed; the person most likely forgot
    // they had one, so: sign in, or choose a new password.
    public static EmailContent AlreadyRegisteredEmail(string firstName, string signInLink, string resetLink) => new()
    {
        Subject = "You already have a SecretariArt account",
        Greeting = $"Hello {firstName},",
        Paragraphs = ["Someone (hopefully you) tried to create a SecretariArt account with this email address. You already have one, so no new account was made and nothing has changed."],
        Link = new EmailLink("To sign in with the password you chose before, open this link", "Sign in", signInLink),
        OtherLink = new EmailLink("Forgotten your password? To choose a new one, open this link within two hours", "Choose a new password", resetLink),
        After = ["If it wasn't you, ignore this email: your account stays as it is."],
        Why = "You get this email because someone tried to create a SecretariArt account with this address.",
    };

    // Register, for an address whose account was started but never confirmed. Not a new confirmation link: whoever
    // started that account chose its password, and it may not have been this address's owner. Choosing a new password
    // with this link confirms the address (ResetPassword), and only the inbox's owner can open it.
    public static EmailContent NotYetConfirmedEmail(string resetLink) => new()
    {
        Subject = "You already have a SecretariArt account",
        Greeting = "Hello,",
        Paragraphs = ["Someone (hopefully you) tried to create a SecretariArt account with this email address. An account with it was started before but its address was never confirmed, so no new account was made."],
        Link = new EmailLink("To finish it, choose a password with this link within two hours", "Choose a password", resetLink),
        After = ["Choosing a password also confirms your address, and then you can sign in. If it wasn't you, ignore this email."],
        Why = "You get this email because someone tried to create a SecretariArt account with this address.",
    };
}
