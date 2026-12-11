using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;

namespace SecretariArt.Services;

// The language saved on a person's account (Greek milestone, owner Q1 A): the switch at the top of every page saves it,
// and signing in reads it back into the browser's culture cookie, so every device the person uses agrees.
public interface ILanguageService
{
    Task<ServiceResult> SaveAsync(string userId, string language);

    // Null when the person never chose (an account from before the Greek milestone).
    Task<string?> GetAsync(string userId);
}

public class LanguageService(SecretariArtDbContext db) : ILanguageService
{
    public async Task<ServiceResult> SaveAsync(string userId, string language)
    {
        if (!Languages.IsKnown(language))
        {
            return ServiceResult.Fail("Choose Ελληνικά or English.");
        }
        // One column, written straight: no tracked user to save, and the account's concurrency stamp stays as it is,
        // so a My account form open in another tab still saves.
        int changed = await db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.Language, language));
        return changed == 1 ? ServiceResult.Ok() : ServiceResult.Fail("We couldn't find your account.");
    }

    public Task<string?> GetAsync(string userId) =>
        db.Users.Where(u => u.Id == userId).Select(u => u.Language).FirstOrDefaultAsync();
}
