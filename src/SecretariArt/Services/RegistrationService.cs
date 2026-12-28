using Microsoft.AspNetCore.Identity;
using SecretariArt.Models;

namespace SecretariArt.Services;

// Why Sign in refused someone Identity didn't allow in (an account whose address isn't confirmed yet).
public enum SignInRefusal
{
    WrongPassword,
    LockedOut,
    NotConfirmed
}

// What a confirmation link does (the confirm page, step 9).
public enum ConfirmLinkState
{
    // A good link for an account still to confirm: the page asks for the password (and, on a post, confirmed it).
    Ready,
    AlreadyConfirmed,
    Expired,
    Invalid,
    // A post with a good link but not the account's password, or after too many wrong ones.
    WrongPassword,
    LockedOut
}

public interface IRegistrationService
{
    // Creates the account, its address not yet confirmed, and queues the confirmation email. An address that already
    // has an account creates nothing and queues "you already have an account" instead, and still answers Succeeded:
    // the page then says the same for both, so it can't be used to find out who has an account (owner, Q5 A).
    // Any other refusal (a password rule Identity still finds) comes back as Identity's errors, for the page to put
    // under their fields: the same whether or not the address is taken.
    // language: the page's ("el" or "en", Languages), for the email (Greek step 2): the same for a new and a taken address.
    Task<IdentityResult> RegisterAsync(ApplicationUser user, string password, string siteUrl, string? returnUrl, string language = Languages.English);

    // "Send the link again": queues a new confirmation email if the address has an account still to confirm; nothing
    // otherwise. The page answers the same either way.
    void SendConfirmationAgain(string email, string siteUrl, string? returnUrl, string language = Languages.English);

    // Why Sign in refused, after PasswordSignInAsync failed:
    // - NotAllowed (RequireConfirmedEmail): Identity says so before it even checks the password, so on its own it would
    //   tell anyone who types an address that it has an account waiting to be confirmed. Here the password is checked
    //   first, counting a wrong one towards the lockout as Identity does: only someone who knows the password hears
    //   that the address needs confirming.
    // - an unknown address: Identity answers at once, without the password hashing a known one costs, so the time to
    //   answer would tell which addresses have accounts (review, step 9). The typed password is checked against a fixed
    //   hash first, so both take as long.
    Task<SignInRefusal> WhyRefusedAsync(string email, string password, SignInResult result);

    Task<ConfirmLinkState> CheckLinkAsync(string? userId, string? code);

    // Confirms the address if the link is good and the password is the account's (review, step 9: someone who signed
    // up with another person's address can't have it confirmed by that person's click; the address's owner, who
    // doesn't know that password, chooses a new one instead, which confirms it). A wrong password counts towards the
    // lockout. Answers what happened (Ready: confirmed now).
    Task<ConfirmLinkState> ConfirmAsync(string? userId, string? code, string password);
}

public class RegistrationService(
    UserManager<ApplicationUser> users, EmailConfirmationTokens tokens, AccountEmailQueue queue, IPasswordHasher<ApplicationUser> hasher,
    TimeProvider clock)
    : IRegistrationService
{
    // A hash of nothing anyone would type, made once, to check an unknown address's password against.
    private static string? _dummyHash;

    private static bool IsTaken(IdentityError error) => error.Code is "DuplicateEmail" or "DuplicateUserName";

    public async Task<IdentityResult> RegisterAsync(ApplicationUser user, string password, string siteUrl, string? returnUrl, string language = Languages.English)
    {
        // The work is the same for a new and a taken address up to the very end: Identity checks and hashes the password
        // first, then finds the address taken (or saves the account). Only the saving differs, a single insert.
        // The creation time goes on the new account's row in that same insert (for a taken address it's simply never
        // saved), so it adds no step to either.
        user.CreatedAt = clock.GetUtcNow().UtcDateTime;
        IdentityResult result = await users.CreateAsync(user, password);
        if (result.Succeeded)
        {
            queue.Enqueue(new AccountEmailRequest(AccountEmailKind.Confirmation, user.Email!, siteUrl, returnUrl, language));
            return result;
        }

        List<IdentityError> others = result.Errors.Where(e => !IsTaken(e)).ToList();
        if (others.Count > 0)
        {
            return IdentityResult.Failed([.. others]);
        }
        queue.Enqueue(new AccountEmailRequest(AccountEmailKind.AlreadyRegistered, user.Email!, siteUrl, returnUrl, language));
        return IdentityResult.Success;
    }

    public void SendConfirmationAgain(string email, string siteUrl, string? returnUrl, string language = Languages.English) =>
        queue.Enqueue(new AccountEmailRequest(AccountEmailKind.Confirmation, email.Trim(), siteUrl, returnUrl, language));

    public async Task<SignInRefusal> WhyRefusedAsync(string email, string password, SignInResult result)
    {
        if (result.IsLockedOut)
        {
            return SignInRefusal.LockedOut;
        }
        ApplicationUser? user = await users.FindByEmailAsync(email.Trim());
        if (user == null)
        {
            var nobody = new ApplicationUser();
            _dummyHash ??= hasher.HashPassword(nobody, Guid.NewGuid().ToString());
            hasher.VerifyHashedPassword(nobody, _dummyHash, password);
            return SignInRefusal.WrongPassword;
        }
        return result.IsNotAllowed && !user.EmailConfirmed ? await CheckPasswordAsync(user, password, SignInRefusal.NotConfirmed) : SignInRefusal.WrongPassword;
    }

    // The password of an account Identity won't sign in yet, checked as Identity would: refused while locked out, a
    // wrong one counted towards the lockout, a right one clearing the count. Answers `right` for the right password.
    private async Task<SignInRefusal> CheckPasswordAsync(ApplicationUser user, string password, SignInRefusal right)
    {
        if (await users.IsLockedOutAsync(user))
        {
            return SignInRefusal.LockedOut;
        }
        if (await users.CheckPasswordAsync(user, password))
        {
            await users.ResetAccessFailedCountAsync(user);
            return right;
        }
        await users.AccessFailedAsync(user);
        return await users.IsLockedOutAsync(user) ? SignInRefusal.LockedOut : SignInRefusal.WrongPassword;
    }

    public async Task<ConfirmLinkState> CheckLinkAsync(string? userId, string? code) => (await ReadLinkAsync(userId, code)).State;

    public async Task<ConfirmLinkState> ConfirmAsync(string? userId, string? code, string password)
    {
        (ConfirmLinkState state, ApplicationUser? user, string token) = await ReadLinkAsync(userId, code);
        if (state != ConfirmLinkState.Ready)
        {
            return state;
        }
        switch (await CheckPasswordAsync(user!, password, SignInRefusal.NotConfirmed))
        {
            case SignInRefusal.LockedOut:
                return ConfirmLinkState.LockedOut;
            case SignInRefusal.WrongPassword:
                return ConfirmLinkState.WrongPassword;
        }
        // Checks the code again (our provider) and saves. Two posts at once both end confirmed: nothing to race for.
        IdentityResult result = await users.ConfirmEmailAsync(user!, token);
        return result.Succeeded ? ConfirmLinkState.Ready : ConfirmLinkState.Invalid;
    }

    private async Task<(ConfirmLinkState State, ApplicationUser? User, string Token)> ReadLinkAsync(string? userId, string? code)
    {
        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(code) || await users.FindByIdAsync(userId) is not ApplicationUser user)
        {
            return (ConfirmLinkState.Invalid, null, "");
        }
        string token = PasswordResetService.DecodeCode(code);
        ConfirmationCode check = await tokens.CheckAsync(UserManager<ApplicationUser>.ConfirmEmailTokenPurpose, token, users, user);
        // A good link (even an old one) opened again after confirming: say it's done rather than "expired".
        ConfirmLinkState state = check == ConfirmationCode.Invalid ? ConfirmLinkState.Invalid
            : user.EmailConfirmed ? ConfirmLinkState.AlreadyConfirmed
            : check == ConfirmationCode.Expired ? ConfirmLinkState.Expired
            : ConfirmLinkState.Ready;
        return (state, user, token);
    }
}
