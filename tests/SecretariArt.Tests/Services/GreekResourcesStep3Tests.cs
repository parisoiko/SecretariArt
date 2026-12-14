using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Services;

// Greek step 3: the words the student and teacher pages look up by a key made at run time (an enum's name in it), which
// the scan of literal keys can't see, are there in both languages; and counted phrases take Greek's two forms.
public partial class GreekResourcesTests
{
    private static void AssertWorded(string english, string greek, string what)
    {
        Assert.False(string.IsNullOrWhiteSpace(english), $"{what}: no English");
        Assert.DoesNotContain(".", english.Replace("e.g.", "").TrimEnd('.'), StringComparison.Ordinal);
        Assert.Matches(@"\p{IsGreek}", greek);
        Assert.NotEqual(english, greek);
    }

    [Fact]
    public void EveryEnumLabel_HasItsWordsInBothLanguages()
    {
        foreach (FloorType floor in Enum.GetValues<FloorType>())
        {
            AssertWorded(floor.Display(), floor.Display(TestCulture.Greek), $"Floor {floor}");
        }
        foreach (RoomFeatures feature in DisplayNames.AllFeatures)
        {
            AssertWorded(feature.Display(), feature.Display(TestCulture.Greek), $"Feature {feature}");
        }
        foreach (PaymentMethod method in Enum.GetValues<PaymentMethod>())
        {
            AssertWorded(method.Display(), method.Display(TestCulture.Greek), $"Method {method}");
        }
        foreach (MembershipRole role in Enum.GetValues<MembershipRole>())
        {
            AssertWorded(role.Label(), role.Label(TestCulture.Greek), $"Role {role}");
        }
        foreach (OrganizationType type in Enum.GetValues<OrganizationType>())
        {
            AssertWorded(type.Display(), type.Display(TestCulture.Greek), $"Type {type}");
        }
        Assert.Equal("Καμία ημέρα", TeachingDays.None.Display(TestCulture.Greek));
        Assert.Equal("Sound system", RoomFeatures.SoundSystem.Display());
        Assert.Equal("Ελαστικό δάπεδο χορού", FloorType.SprungDanceFloor.Display(TestCulture.Greek));
        Assert.Equal("Acting (τμήμα A)", new CourseGroup { Name = "A", Course = new Course { Name = "Acting" } }.Title(TestCulture.Greek));
        Assert.Equal("Acting (group A)", new CourseGroup { Name = "A", Course = new Course { Name = "Acting" } }.Title());
    }

    // Keys built from a role: "Home.WantsToJoin.Student", "Requests.JoinAs.Teacher".
    [Fact]
    public void EveryRoleSentence_OnHome_IsInBothLanguages()
    {
        foreach (MembershipRole role in Enum.GetValues<MembershipRole>())
        {
            foreach (string key in new[] { $"Home.WantsToJoin.{role}", $"Requests.JoinAs.{role}" })
            {
                AssertWorded(ResourceText.Get<SharedText>(key, TestCulture.English), ResourceText.Get<SharedText>(key, TestCulture.Greek), key);
            }
        }
        // Greek names the role as a quoted label, never as a noun about the person (owner, Q6 A).
        Assert.Equal("ζητά ένταξη ως «Σπουδαστής»", ResourceText.Get<SharedText>("Home.WantsToJoin.Student", TestCulture.Greek));
    }

    // Greek, like English, has a form for one and a form for more: "Απομένει 1 θέση", "Απομένουν 3 θέσεις".
    [Theory]
    [InlineData("Places.Left", 1, "Απομένει 1 θέση", "1 place left")]
    [InlineData("Places.Left", 3, "Απομένουν 3 θέσεις", "3 places left")]
    [InlineData("Hours", 1, "1 ώρα", "1 hour")]
    [InlineData("Hours", 24, "24 ώρες", "24 hours")]
    [InlineData("Week.Clashes", 1, "1 ώρα μαθήματος συγκρούεται.", "1 class clashes.")]
    [InlineData("Week.Clashes", 2, "2 ώρες μαθήματος συγκρούονται.", "2 classes clash.")]
    public void ScheduleCounts_TakeTheirGreekForm(string key, int count, string greek, string english)
    {
        Assert.Equal(greek, ResourceText.Plural<ScheduleText>(key, count, TestCulture.Greek));
        Assert.Equal(english, ResourceText.Plural<ScheduleText>(key, count, TestCulture.English));
    }

    [Theory]
    [InlineData(1, "1 αίτημα ένταξης για εξέταση", "1 join request to review")]
    [InlineData(4, "4 αιτήματα ένταξης για εξέταση", "4 join requests to review")]
    public void HomeCounts_TakeTheirGreekForm(int count, string greek, string english)
    {
        Assert.Equal(greek, ResourceText.Plural<SharedText>("Home.JoinRequestsToReview", count, TestCulture.Greek));
        Assert.Equal(english, ResourceText.Plural<SharedText>("Home.JoinRequestsToReview", count, TestCulture.English));
        Assert.Equal(count == 1 ? "1 ώρα μαθήματος" : $"{count} ώρες μαθήματος", ResourceText.Plural<PaymentsText>("Charge.Classes", count, TestCulture.Greek));
    }

    // A clash with another school's class says what it said before, and only that: the course, the school and the times.
    [Fact]
    public void AClash_SaysTheSame_InEachLanguage()
    {
        var clash = new PersonalClash("Ballet", "Patras Dance Studio", new TimeOnly(18, 0), new TimeOnly(19, 30));
        Assert.Equal("Clashes with Ballet at Patras Dance Studio (18:00–19:30).", clash.Words());
        Assert.Equal("Συγκρούεται με ώρα του μαθήματος Ballet στη σχολή Patras Dance Studio (18:00–19:30).", clash.Words(TestCulture.Greek));
    }

    // The availability refusal the endpoint and the service share is a key with words in both languages.
    [Fact]
    public void TheAvailabilityRefusal_IsAKey_WithWords()
    {
        Assert.Equal("You can post availability only where you're an approved teacher.",
            ResourceText.Get<ScheduleText>(AvailabilityService.NotATeacher, TestCulture.English));
        Assert.Matches(@"\p{IsGreek}", ResourceText.Get<ScheduleText>(AvailabilityService.NotATeacher, TestCulture.Greek));
    }
}
