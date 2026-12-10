using Microsoft.EntityFrameworkCore;

namespace SecretariArt.Data;

public static class StoredUpdates
{
    // A row changed with ExecuteUpdate (a conditional claim) is changed in the database only: the change tracker
    // doesn't see it. If this context already tracks a copy of the row (loaded earlier in the same request or test),
    // `apply` brings that copy up to date, as stored: the values it sets are not saved again, and anything else
    // already changed on the copy stays to be saved as before.
    public static void AsStored<T>(this DbContext db, T? tracked, Action<T> apply) where T : class
    {
        if (tracked == null)
        {
            return;
        }
        var entry = db.Entry(tracked);
        entry.DetectChanges();
        var changedBefore = entry.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).ToHashSet();
        apply(tracked);
        entry.DetectChanges();
        foreach (var property in entry.Properties.Where(p => p.IsModified && !changedBefore.Contains(p.Metadata.Name)))
        {
            property.OriginalValue = property.CurrentValue;
            property.IsModified = false;
        }
    }
}
