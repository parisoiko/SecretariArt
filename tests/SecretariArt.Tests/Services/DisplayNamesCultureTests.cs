using System.Globalization;
using SecretariArt.Models;

namespace SecretariArt.Tests.Services;

// Dates, days and money the Greek way and the British way (Greek milestone, step 1), and British English when no
// culture is given, whatever the thread's: a notice worded for one person mustn't follow the language of the person
// whose click made it.
public class DisplayNamesCultureTests
{
    private static readonly CultureInfo English = TestCulture.English, Greek = TestCulture.Greek;
    private static readonly DateOnly Thursday = new(2026, 12, 3);

    [Fact]
    public void Tests_RunInBritishEnglish()
    {
        // TestCulture pins every test thread, so these results don't depend on the machine's language.
        Assert.Equal("en-GB", CultureInfo.CurrentCulture.Name);
        Assert.Equal("en-GB", CultureInfo.CurrentUICulture.Name);
    }

    [Fact]
    public void Dates_InEachLanguage()
    {
        Assert.Equal("Thursday 3 December", DisplayNames.LongDate(Thursday, English));
        Assert.Equal("Πέμπτη 3 Δεκεμβρίου", DisplayNames.LongDate(Thursday, Greek));

        Assert.Equal("Thursday, 3 December", DisplayNames.DayAndDate(Thursday, English));
        Assert.Equal("Πέμπτη, 3 Δεκεμβρίου", DisplayNames.DayAndDate(Thursday, Greek));

        Assert.Equal("December 2026", DisplayNames.MonthName(Thursday, English));
        Assert.Equal("Δεκέμβριος 2026", DisplayNames.MonthName(Thursday, Greek));

        Assert.Equal("Thu 3 Dec", DisplayNames.ShortDate(Thursday, English));
        Assert.Equal("Πέμ 3 Δεκ", DisplayNames.ShortDate(Thursday, Greek));

        var removed = new DateTime(2026, 12, 8, 14, 5, 0);
        Assert.Equal("8 Dec", DisplayNames.DayMonth(removed, English));
        Assert.Equal("8 Δεκ", DisplayNames.DayMonth(removed, Greek));
        Assert.Equal("8 Dec 2026, 14:05", DisplayNames.DayMonthYearTime(removed, English));
        Assert.Equal("8 Δεκ 2026, 14:05", DisplayNames.DayMonthYearTime(removed, Greek));
    }

    [Fact]
    public void Days_InEachLanguage()
    {
        Assert.Equal("Tue", DayOfWeek.Tuesday.Short(English));
        Assert.Equal("Τρί", DayOfWeek.Tuesday.Short(Greek));
        Assert.Equal("Tuesday 18:00–19:30", DisplayNames.TimeRange(DayOfWeek.Tuesday, new TimeOnly(18, 0), new TimeOnly(19, 30), English));
        Assert.Equal("Τρίτη 18:00–19:30", DisplayNames.TimeRange(DayOfWeek.Tuesday, new TimeOnly(18, 0), new TimeOnly(19, 30), Greek));

        TeachingDays weekdays = TeachingDays.Monday | TeachingDays.Tuesday | TeachingDays.Wednesday | TeachingDays.Thursday | TeachingDays.Friday;
        Assert.Equal("Mon–Fri", weekdays.Display(English));
        Assert.Equal("Δευ–Παρ", weekdays.Display(Greek));
        Assert.Equal("Mon, Wed", (TeachingDays.Monday | TeachingDays.Wednesday).Display(English));
        Assert.Equal("Δευ, Τετ", (TeachingDays.Monday | TeachingDays.Wednesday).Display(Greek));
    }

    [Fact]
    public void Money_InEachLanguage()
    {
        Assert.Equal("€1,234.50", DisplayNames.Money(1234.5m, English));
        Assert.Equal("1.234,50 €", DisplayNames.Money(1234.5m, Greek));
        Assert.Equal("−€12.00", DisplayNames.Money(-12m, English));
        Assert.Equal("−12,00 €", DisplayNames.Money(-12m, Greek));
    }

    // Services word notices and charges for other people: without a culture they are British English, never the
    // culture of the request or thread they happen to run on (an admin reading Greek).
    [Fact]
    public void WithoutACulture_ItsBritishEnglish_EvenOnAGreekThread()
    {
        (string money, string date, string day, string days) = TestCulture.In(Greek, () => (
            DisplayNames.Money(1234.5m),
            DisplayNames.LongDate(Thursday),
            DisplayNames.TimeRange(DayOfWeek.Tuesday, new TimeOnly(18, 0), new TimeOnly(19, 30)),
            (TeachingDays.Monday | TeachingDays.Wednesday).Display()));

        Assert.Equal("€1,234.50", money);
        Assert.Equal("Thursday 3 December", date);
        Assert.Equal("Tuesday 18:00–19:30", day);
        Assert.Equal("Mon, Wed", days);
    }

    [Theory]
    [InlineData("el", "el-GR")]
    [InlineData("en", "en-GB")]
    [InlineData(null, "en-GB")]
    [InlineData("fr", "en-GB")]
    public void Languages_MapToTheirCultures(string? language, string culture)
    {
        Assert.Equal(culture, Languages.Culture(language).Name);
    }

    [Theory]
    [InlineData("el-GR", "el")]
    [InlineData("el", "el")]
    [InlineData("en-GB", "en")]
    [InlineData("en-US", "en")]
    [InlineData("fr-FR", "en")]
    public void Cultures_SpeakALanguage(string culture, string language)
    {
        Assert.Equal(language, Languages.Of(CultureInfo.GetCultureInfo(culture)));
    }

    // Truncate (a bell notice cut to its column) never splits a character outside the basic plane in two.
    [Fact]
    public void Truncate_NeverSplitsAnEmojiInTwo()
    {
        string text = "Athens 🎭 Drama";   // the mask is two UTF-16 units, at 7 and 8

        Assert.Equal("Athens …", DisplayNames.Truncate(text, 9));      // would end on its first half: it goes whole
        Assert.Equal("Athens 🎭…", DisplayNames.Truncate(text, 10));   // fits whole
        Assert.Equal("Athens …", DisplayNames.Truncate(text, 8));
        Assert.Equal(text, DisplayNames.Truncate(text, text.Length));
        Assert.All(Enumerable.Range(2, text.Length), n => Assert.DoesNotContain('�', System.Text.Encoding.UTF8.GetString(
            System.Text.Encoding.UTF8.GetBytes(DisplayNames.Truncate(text, n)))));
    }

    // QA L10: a quoted reason is cut between words (spaces, line breaks, tabs, no-break spaces), else like Truncate,
    // never between the two halves of an emoji; with no room for a character and "…", only what fits.
    [Theory]
    [InlineData("Thank you for your interest", 24, "Thank you for your…")]
    [InlineData("Thank you\nfor your interest", 12, "Thank you…")]
    [InlineData("Thank you\tfor your interest", 12, "Thank you…")]
    [InlineData("Thank you\u00A0for your interest", 12, "Thank you…")]
    [InlineData("Supercalifragilistic", 10, "Supercali…")]
    [InlineData("Short", 5, "Short")]
    [InlineData("Short", 1, "…")]
    [InlineData("Short", 0, "")]
    public void CutAtWord_CutsBetweenWords(string text, int maxLength, string cut)
    {
        Assert.Equal(cut, DisplayNames.CutAtWord(text, maxLength));
    }

    [Fact]
    public void CutAtWord_NeverSplitsAnEmoji()
    {
        // "abcdefgh" then an emoji (two chars) at 8–9: a cut after 9 characters would keep half of it.
        string cut = DisplayNames.CutAtWord("abcdefgh\U0001F3ADxyz", 10);

        Assert.Equal("abcdefgh…", cut);
        Assert.DoesNotContain('�', System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(cut)));
    }
}
