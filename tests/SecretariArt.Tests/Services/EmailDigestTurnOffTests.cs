using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// A grouped email keeps its turn-off link only when every change in it is turned off by the same switch. The switch
// is the setting's Key, not its Topic: once emails are worded in each person's language (Greek step 7) the same switch
// has two topics. Rows queued before the Key was kept still merge, known by their English topic.
public class EmailDigestTurnOffTests
{
    private static EmailContent Change(string sentence, EmailTurnOff? turnOff) => new()
    {
        Subject = "Athens Drama School: your classes changed", Greeting = "Hello Giorgos,", Paragraphs = [sentence],
        Why = "Because.", School = "Athens Drama School", FromSchool = true, TurnOff = turnOff,
    };

    private static EmailTurnOff Off(string topic, string? key) => new(topic, "https://x/off", "https://x/one-click", key);

    [Fact]
    public void TheSameSetting_InTwoWordings_KeepsTheLink()
    {
        EmailContent merged = EmailDigest.Merge([
            Change("Acting I moved.", Off("class changes", "ClassChanges")),
            Change("Voice moved.", Off("αλλαγές στις ώρες μαθημάτων", "ClassChanges")),
        ]);

        Assert.NotNull(merged.TurnOff);
    }

    [Fact]
    public void RowsQueuedBeforeTheKey_StillMerge_ByTheirEnglishTopic()
    {
        EmailContent old = Change("Acting I moved.", Off("class changes", null));
        EmailContent now = Change("Voice moved.", Off("αλλαγές στις ώρες μαθημάτων", "ClassChanges"));

        Assert.Equal("ClassChanges", old.TurnOff!.SettingKey);
        Assert.NotNull(EmailDigest.Merge([old, now]).TurnOff);
        Assert.NotNull(EmailDigest.Merge([old, Change("Voice moved.", Off("class changes", null))]).TurnOff);
    }

    [Fact]
    public void DifferentSettings_OrOneThatCantBeTurnedOff_LoseTheLink()
    {
        Assert.Null(EmailDigest.Merge([
            Change("Acting I moved.", Off("class changes", "ClassChanges")),
            Change("A check-in cancelled.", Off("cancelled check-ins", "CheckInsCancelled")),
        ]).TurnOff);
        Assert.Null(EmailDigest.Merge([Change("Acting I moved.", Off("class changes", "ClassChanges")), Change("Something.", null)]).TurnOff);
    }
}
