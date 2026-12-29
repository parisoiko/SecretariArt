using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Client.Text;
using SecretariArt.Data;
using SecretariArt.Models;

namespace SecretariArt.Services;

// Reading a school's membership history (step 4: one person's page; step 5: the school-wide Member changes). Read only: the events are written by
// MembershipHistory.Add with each change, and nothing that decides what someone may do reads them.
public interface IMembershipHistoryService
{
    // One person's history at this school, newest first, with the roles they hold or held here. Null when they have no
    // membership row at this school (another school's person, or a made-up id): the page then answers "not found" and
    // shows nothing of them, whichever school they belong to.
    Task<PersonHistory?> GetPersonAsync(int organizationId, string userId);

    // Member changes: every event at this school, newest first, a page at a time, narrowed to people whose first or last
    // name holds every word of the search, in any order. The cursor only says where in this school's list to start: one made up, or copied from
    // another school, still reads this school's rows only.
    Task<SchoolChangesPage> GetChangesAsync(int organizationId, string? search, ChangesCursor? cursor);
}

// One event on Member changes: whom it happened to (their name now, never an address), and the event as the person's page
// shows it.
public record SchoolChange(string FirstName, string LastName, MembershipHistoryEntry Event)
{
    public string FullName => $"{FirstName} {LastName}";
}

// A page of Member changes, newest first. Newer / Older: where the links next to it start, null when there's nothing
// that way.
public record SchoolChangesPage(IReadOnlyList<SchoolChange> Changes, ChangesCursor? Newer, ChangesCursor? Older);

// Where a page of Member changes starts: just past one event, by its stored time and id (At, then Id, so events at the
// same moment keep one order and an event recorded between two pages never repeats or skips a row). Older = the events
// after it in the list (older ones); otherwise the ones before it (newer). Written in the address as "{ticks}-{id}":
// numbers only.
public record ChangesCursor(DateTime At, int Id, bool Older)
{
    public string Value => FormattableString.Invariant($"{At.Ticks}-{Id}");

    // Null for anything that isn't two plain numbers in range: the page then starts at the newest change.
    public static ChangesCursor? Parse(string? value, bool older)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 30)
        {
            return null;
        }
        string[] parts = value.Split('-');
        if (parts.Length != 2
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int id)
            || ticks > DateTime.MaxValue.Ticks)
        {
            return null;
        }
        return new ChangesCursor(new DateTime(ticks, DateTimeKind.Utc), id, older);
    }
}

// Person: their name only (the page shows no address). Roles: each membership row here (role + status now), in role
// order. Events: newest first.
public record PersonHistory(string FirstName, string LastName, IReadOnlyList<(MembershipRole Role, MembershipStatus Status)> Roles,
    IReadOnlyList<MembershipHistoryEntry> Events)
{
    public string FullName => $"{FirstName} {LastName}";
}

// One event, as the pages word it: facts, plus the current name of whoever did it (ById's account now, never an
// address). ByName is null when nobody was recorded.
public record MembershipHistoryEntry(int Id, string UserId, MembershipRole Role, MembershipEventKind Kind, DateTime At,
    string? ById, string? ByName, string? Reason, bool FromBefore);

public class MembershipHistoryService(SecretariArtDbContext db) : IMembershipHistoryService
{
    public const int ChangesPageSize = 50;

    // Longer searches are cut to this: no first or last name is longer (100 each, the account's columns).
    public const int SearchMaxLength = 100;

    public async Task<PersonHistory?> GetPersonAsync(int organizationId, string userId)
    {
        // The membership rows first: no row at this school, no page, and nothing about the person is read.
        var rows = await db.Memberships.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId)
            .Select(m => new { m.Role, m.Status, m.User!.FirstName, m.User.LastName })
            .ToListAsync();
        if (rows.Count == 0)
        {
            return null;
        }

        // Sorted by stored values (At, then Id for events at the same moment), newest first.
        List<MembershipHistoryEntry> events = await db.MembershipEvents.AsNoTracking()
            .Where(e => e.OrganizationId == organizationId && e.UserId == userId)
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Select(e => new MembershipHistoryEntry(e.Id, e.UserId, e.Role, e.Kind, e.At, e.ById,
                e.By == null ? null : e.By.FirstName + " " + e.By.LastName, e.Reason, e.FromBefore))
            .ToListAsync();

        // Role order in memory: the database would order the stored text (Student before Teacher).
        return new PersonHistory(rows[0].FirstName, rows[0].LastName,
            rows.OrderBy(r => r.Role).Select(r => (r.Role, r.Status)).ToList(), events);
    }

    public async Task<SchoolChangesPage> GetChangesAsync(int organizationId, string? search, ChangesCursor? cursor)
    {
        // The school from the route, always; the search and the cursor only narrow it.
        IQueryable<MembershipEvent> school = db.MembershipEvents.AsNoTracking().Where(e => e.OrganizationId == organizationId);
        string? term = Search(search);
        if (term != null)
        {
            // The person's first or last name: never who did it, never the reason. Word by word, in any order: every
            // word must be in the first or the last name, so "Eleni Pap" and "Pap Eleni" both find Eleni Papadopoulou
            // (offices often write the surname first). Matched in memory with TextMatch, blind to case and accents like
            // the Members and Books searches (Greek is often typed without accents, "Δημητρα" for "Δήμητρα"; SQL Server's
            // collation keeps accents apart, SQLite's case too). Only this school's people are read: everyone with a
            // membership row here, as every event's person has.
            var people = await db.Memberships.AsNoTracking()
                .Where(m => m.OrganizationId == organizationId)
                .Select(m => new { m.UserId, m.User!.FirstName, m.User.LastName })
                .Distinct()
                .ToListAsync();
            string[] words = term.Split(' ');
            string[] ids = people
                .Where(p => words.All(w => TextMatch.Contains(p.FirstName, w) || TextMatch.Contains(p.LastName, w)))
                .Select(p => p.UserId).Distinct().ToArray();
            if (ids.Length == 0)
            {
                return new SchoolChangesPage([], null, null);
            }
            // EF.Parameter sends the ids as ONE parameter (a JSON array, read with OPENJSON on SQL Server, json_each on
            // SQLite) rather than one parameter per id, so a search matching thousands of people never meets SQL
            // Server's limit of 2,100 parameters, and no chunking (which would break the single ordered query) is needed.
            school = school.Where(e => EF.Parameter(ids).Contains(e.UserId));
        }

        List<SchoolChange> changes = cursor == null ? [] : await PageAsync(school, cursor);
        // Newer than the newest: fewer than a page left that way, so the list starts again at the top. A cursor past the
        // end (or made up) shows the top too.
        if (cursor == null || changes.Count == 0 || (!cursor.Older && changes.Count < ChangesPageSize))
        {
            changes = await PageAsync(school, null);
        }
        if (changes.Count == 0)
        {
            return new SchoolChangesPage([], null, null);
        }

        MembershipHistoryEntry first = changes[0].Event, last = changes[^1].Event;
        bool anyNewer = await After(school, first.At, first.Id, older: false).AnyAsync();
        bool anyOlder = await After(school, last.At, last.Id, older: true).AnyAsync();
        return new SchoolChangesPage(changes,
            anyNewer ? new ChangesCursor(first.At, first.Id, Older: false) : null,
            anyOlder ? new ChangesCursor(last.At, last.Id, Older: true) : null);
    }

    // Trimmed, inner spaces run together ("Eleni  Pap" is "Eleni Pap", so splitting on a space gives its words), and cut
    // to the longest name; null when there's nothing to search for.
    public static string? Search(string? search)
    {
        string term = Regex.Replace(search ?? "", @"\s+", " ").Trim();
        if (term.Length > SearchMaxLength)
        {
            term = term[..SearchMaxLength].TrimEnd();
        }
        return term.Length == 0 ? null : term;
    }

    // One page, newest first: from the top, past the cursor going older, or the page just above it going newer (read
    // oldest first from the cursor, then turned round).
    private static async Task<List<SchoolChange>> PageAsync(IQueryable<MembershipEvent> school, ChangesCursor? cursor)
    {
        IQueryable<MembershipEvent> query = cursor == null ? school : After(school, cursor.At, cursor.Id, cursor.Older);
        bool newer = cursor is { Older: false };
        query = newer
            ? query.OrderBy(e => e.At).ThenBy(e => e.Id)
            : query.OrderByDescending(e => e.At).ThenByDescending(e => e.Id);
        List<SchoolChange> page = await query.Take(ChangesPageSize)
            .Select(e => new SchoolChange(e.User!.FirstName, e.User.LastName,
                new MembershipHistoryEntry(e.Id, e.UserId, e.Role, e.Kind, e.At, e.ById,
                    e.By == null ? null : e.By.FirstName + " " + e.By.LastName, e.Reason, e.FromBefore)))
            .ToListAsync();
        if (newer)
        {
            page.Reverse();
        }
        return page;
    }

    // The events strictly past (at, id) in the list's order: older ones, or newer ones.
    private static IQueryable<MembershipEvent> After(IQueryable<MembershipEvent> school, DateTime at, int id, bool older) =>
        older
            ? school.Where(e => e.At < at || (e.At == at && e.Id < id))
            : school.Where(e => e.At > at || (e.At == at && e.Id > id));
}
