using Microsoft.EntityFrameworkCore;
using SecretariArt.Models;

namespace SecretariArt.Tests.Integration;

// Membership history, step 3: a freshly seeded demo database has history too (the migration's fill-in ran before the
// demo people existed), filled in from their memberships and marked FromBefore. Its own app: a fresh database, read
// before any other test changes it.
public sealed class DemoHistoryTests(DemoHistoryTests.App factory) : IClassFixture<DemoHistoryTests.App>
{
    public sealed class App : SecretariArtFactory;

    private List<(string Email, string School, MembershipRole Role, MembershipEventKind Kind, string? By)> Events() =>
        factory.Query(db => db.MembershipEvents.AsNoTracking()
            .Select(e => new { e.User!.Email, School = e.Organization!.InviteCode, e.Role, e.Kind, By = e.By!.Email, e.FromBefore })
            .ToList()
            .Select(e => { Assert.True(e.FromBefore); return (e.Email!, e.School!, e.Role, e.Kind, e.By); })
            .ToList());

    [Fact]
    public void AFreshDemoDatabase_HasEachMembershipsHistory_FilledIn_Once()
    {
        var events = Events();

        Assert.Contains(("eleni@demo.secretariart.app", "ATHENS26", MembershipRole.Admin, MembershipEventKind.FirstAdmin, (string?)null), events);
        Assert.Contains(("nikos@demo.secretariart.app", "PATRAS26", MembershipRole.Admin, MembershipEventKind.FirstAdmin, (string?)null), events);
        Assert.Contains(("giorgos@demo.secretariart.app", "ATHENS26", MembershipRole.Student, MembershipEventKind.Asked, "giorgos@demo.secretariart.app"), events);
        Assert.Contains(("giorgos@demo.secretariart.app", "ATHENS26", MembershipRole.Student, MembershipEventKind.Approved, (string?)null), events);
        Assert.Contains(("dimitra@demo.secretariart.app", "PATRAS26", MembershipRole.Student, MembershipEventKind.Approved, (string?)null), events);
        // Katerina is still waiting: asked, nothing else.
        Assert.Equal([MembershipEventKind.Asked], events.Where(e => e.Email == "katerina@demo.secretariart.app").Select(e => e.Kind));
        // Every teacher and student row asked once; no turn-downs or removals invented.
        int teachersAndStudents = factory.Query(db => db.Memberships.Count(m => m.Role != MembershipRole.Admin));
        Assert.Equal(teachersAndStudents, events.Count(e => e.Kind == MembershipEventKind.Asked));
        Assert.DoesNotContain(events, e => e.Kind is MembershipEventKind.TurnedDown or MembershipEventKind.Removed);
    }
}
