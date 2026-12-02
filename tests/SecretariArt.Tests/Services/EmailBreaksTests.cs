using SecretariArt.Client.Text;

namespace SecretariArt.Tests.Services;

public class EmailBreaksTests
{
    [Theory]
    [InlineData("puppets@ioannina.test.app", "puppets|@ioannina|.test|.app")]
    [InlineData("<b>@x", "<b>|@x")]
    [InlineData(".hidden@x", ".hidden|@x")] // never an empty first piece
    [InlineData("", "")]
    public void Email_MayWrapBeforeTheAtAndEachDot(string email, string expected) =>
        Assert.Equal(expected, string.Join("|", EmailBreaks.BreakPoints(email)));
}
