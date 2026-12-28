using Microsoft.AspNetCore.Identity;

namespace SecretariArt.Models;

// One account per person. What someone can do in an organisation comes from their memberships, not from the account.
public class ApplicationUser : IdentityUser
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";

    // The language the person reads the site and their emails in (Languages: "el" or "en"): chosen with the switch at
    // the top of every page, or the one the page was in when they registered (owner, Q2 A). Null: an account from
    // before the Greek milestone that never chose.
    public string? Language { get; set; }

    // When the account was made (UTC, from TimeProvider): the clean-up of never-confirmed accounts counts its days from
    // here. Null: a confirmed account from before it was recorded (nothing reads it for them). Unconfirmed accounts from
    // before then were given the moment the migration ran (AccountCreatedAndLinkTimes), so none is judged on a guess.
    public DateTime? CreatedAt { get; set; }

    // When an account email last carried a link to this account (confirmation, reset, "choose a password"; UTC). Stamped
    // by AccountEmailSender with a conditional update before the link is made, so the clean-up never removes an account
    // whose link could still work. Written only by that update (never by SaveChanges, see SecretariArtDbContext).
    public DateTime? LastAccountLinkAt { get; set; }

    public string FullName => $"{FirstName} {LastName}";

    // "ΑΠ" for Ανδρέας Παπαδόπουλος: the round avatar in lists and the header.
    public string Initials => string.Concat(FirstName.Trim().Take(1).Concat(LastName.Trim().Take(1))).ToUpperInvariant();

    public List<Membership> Memberships { get; set; } = [];
}
