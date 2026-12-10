using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using SecretariArt.Models;

namespace SecretariArt.Services;

// What a confirmation link's code says when it is checked (email notifications step 9).
public enum ConfirmationCode
{
    Valid,
    Expired,
    // Changed, cut short, for another account, or from before the password was reset.
    Invalid
}

// The code in a "confirm your email address" link (step 9), as Identity's token provider for email confirmation
// (IdentityOptions.Tokens.EmailConfirmationTokenProvider), so UserManager.GenerateEmailConfirmationTokenAsync and
// ConfirmEmailAsync use it. Why our own rather than Identity's DataProtectorTokenProvider:
// - its own lifespan: Identity's one setting (DataProtectionTokenProviderOptions) is two hours for password reset links,
//   which is short for a confirmation someone may only open the next morning. A confirmation link works for 24 hours
//   (Identity's own default lifespan).
// - it can say "expired" apart from "doesn't work" (Identity's only answers true or false), so the confirm page can
//   tell the person their link is simply old;
// - the clock is TimeProvider, so the tests can let a link expire.
// The code holds when it was made, the account, the purpose and the account's security stamp, encrypted and signed with
// Data Protection (purpose-bound keys, persisted with the others). A password reset changes the stamp, so older links
// stop working.
public class EmailConfirmationTokens(IDataProtectionProvider protection, TimeProvider clock) : IUserTwoFactorTokenProvider<ApplicationUser>
{
    public const string ProviderName = "SecretariArtEmailConfirmation";
    public static readonly TimeSpan Lifespan = TimeSpan.FromHours(24);

    private readonly IDataProtector _protector = protection.CreateProtector("SecretariArt.EmailConfirmation.v1");

    public async Task<string> GenerateAsync(string purpose, UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(clock.GetUtcNow().UtcTicks);
            writer.Write(user.Id);
            writer.Write(purpose);
            writer.Write(await manager.GetSecurityStampAsync(user) ?? "");
        }
        return Convert.ToBase64String(_protector.Protect(stream.ToArray()));
    }

    public async Task<bool> ValidateAsync(string purpose, string token, UserManager<ApplicationUser> manager, ApplicationUser user) =>
        await CheckAsync(purpose, token, manager, user) == ConfirmationCode.Valid;

    public async Task<ConfirmationCode> CheckAsync(string purpose, string token, UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        long ticks;
        string userId, tokenPurpose, stamp;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(_protector.Unprotect(Convert.FromBase64String(token))));
            ticks = reader.ReadInt64();
            userId = reader.ReadString();
            tokenPurpose = reader.ReadString();
            stamp = reader.ReadString();
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or EndOfStreamException or IOException)
        {
            return ConfirmationCode.Invalid;
        }

        if (userId != user.Id || tokenPurpose != purpose || stamp != (await manager.GetSecurityStampAsync(user) ?? ""))
        {
            return ConfirmationCode.Invalid;
        }
        return new DateTimeOffset(ticks, TimeSpan.Zero) + Lifespan < clock.GetUtcNow() ? ConfirmationCode.Expired : ConfirmationCode.Valid;
    }

    // A link, never a code typed from a phone screen.
    public Task<bool> CanGenerateTwoFactorTokenAsync(UserManager<ApplicationUser> manager, ApplicationUser user) => Task.FromResult(false);
}
