using System.Net;
using System.Text.RegularExpressions;

namespace SecretariArt.Tests.Integration;

// QA B14: after a refused form, a screen reader should read each field with "invalid" and the reason together. So every
// field marked aria-invalid="true" names its message in aria-describedby (the message first, then any hint), every id it
// names is on the page, and no message is left unnamed by a field.
public static partial class FieldErrorAssertions
{
    public static void AssertErrorsLinked(string html, params string[] messages)
    {
        HashSet<string> named = CheckInvalidFields(html);
        foreach (string message in messages)
        {
            Assert.True(named.Any(id => Message(html, id)?.Contains(message) == true), $"\"{message}\" isn't in a message an invalid field names.");
        }
    }

    // The same, and each of these fields (by id) is invalid and names a message holding this text first.
    public static void AssertErrorsLinked(string html, IDictionary<string, string> messageByField)
    {
        CheckInvalidFields(html);
        foreach ((string fieldId, string message) in messageByField)
        {
            string? tag = InvalidTags().Matches(html).Select(m => m.Value).FirstOrDefault(t => Regex.IsMatch(t, $@"\sid=""{Regex.Escape(fieldId)}"""));
            Assert.True(tag != null, $"The field #{fieldId} isn't marked invalid.");
            string first = DescribedBy().Match(tag!).Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            string? shown = Message(html, first);
            Assert.True(shown?.Contains(message) == true, $"#{fieldId} names \"{first}\", which holds \"{shown}\", not \"{message}\".");
        }
    }

    // QA E4: on any page, refused or not, every id a field names in aria-describedby is there, once (an empty message
    // element stands in until there's something to say).
    public static void AssertDescribedByOnPage(string html)
    {
        List<string> fields = DescribedTags().Matches(html).Select(m => m.Value).ToList();
        Assert.True(fields.Count > 0, "No field names anything in aria-describedby.");
        foreach (string tag in fields)
        {
            foreach (string id in DescribedBy().Match(tag).Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                Assert.True(Regex.Matches(html, $@"\sid=""{Regex.Escape(id)}""").Count == 1, $"aria-describedby names \"{id}\", which isn't on the page once: {tag}");
            }
        }
    }

    // Milestone 8: a refusal that belongs to a field leaves no alert above the form (FormAlert's class)...
    public static void AssertNoFormAlert(string html) => Assert.DoesNotContain("form-alert", html);

    // ...and one about the whole form shows it, focusable from script (tabindex -1, for site.js), with no field marked.
    // (A page with several forms gives each alert its own id.)
    public static void AssertFormAlert(string html, string message, string id = "form-alert")
    {
        Match alert = Regex.Match(html, $"""<div id="{Regex.Escape(id)}" class="alert alert-danger form-alert[^"]*" role="alert" tabindex="-1">([^<]*)</div>""");
        Assert.True(alert.Success, $"No focusable form alert #{id}.");
        Assert.Contains(message, WebUtility.HtmlDecode(alert.Groups[1].Value));
        Assert.DoesNotContain("aria-invalid=\"true\"", html);
    }

    private static HashSet<string> CheckInvalidFields(string html)
    {
        List<string> invalid = InvalidTags().Matches(html).Select(m => m.Value).ToList();
        Assert.True(invalid.Count > 0, "No field is marked aria-invalid=\"true\".");

        var named = new HashSet<string>();
        foreach (string tag in invalid)
        {
            Match describedBy = DescribedBy().Match(tag);
            Assert.True(describedBy.Success, $"An invalid field doesn't name its message: {tag}");
            string[] ids = describedBy.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (string id in ids)
            {
                Assert.True(Regex.Matches(html, $@"\sid=""{Regex.Escape(id)}""").Count == 1, $"aria-describedby names \"{id}\", which isn't on the page once: {tag}");
            }
            // The message comes first, and holds text.
            Assert.False(string.IsNullOrWhiteSpace(Message(html, ids[0])), $"The first id a field names, \"{ids[0]}\", holds no message: {tag}");
            named.UnionWith(ids);
        }

        // Every message shown (whatever the order of its attributes) has an id that a field names.
        foreach (Match shown in MessageTags().Matches(html))
        {
            Match id = IdAttribute().Match(shown.Value);
            Assert.True(id.Success && named.Contains(id.Groups[1].Value), $"A message isn't named by any invalid field: {shown.Value}");
        }
        return named;
    }

    // The text of the message element with this id, decoded; null if that element isn't a message.
    private static string? Message(string html, string id)
    {
        Match element = Regex.Match(html, $@"<(\w+)\b(?=[^>]*\sid=""{Regex.Escape(id)}"")([^>]*)>(.*?)</\1>", RegexOptions.Singleline);
        return element.Success && ClassInvalidFeedback().IsMatch(element.Groups[2].Value)
            ? WebUtility.HtmlDecode(element.Groups[3].Value).Trim() : null;
    }

    [GeneratedRegex(@"<(?:input|select|textarea)\b[^>]*\baria-invalid=""true""[^>]*>")]
    private static partial Regex InvalidTags();

    [GeneratedRegex(@"<(?:input|select|textarea)\b[^>]*\baria-describedby=""[^""]*""[^>]*>")]
    private static partial Regex DescribedTags();

    [GeneratedRegex(@"\baria-describedby=""([^""]*)""")]
    private static partial Regex DescribedBy();

    [GeneratedRegex(@"<\w+\b[^>]*\sclass=""[^""]*\binvalid-feedback\b[^""]*""[^>]*>")]
    private static partial Regex MessageTags();

    [GeneratedRegex(@"\sclass=""[^""]*\binvalid-feedback\b")]
    private static partial Regex ClassInvalidFeedback();

    [GeneratedRegex(@"\sid=""([^""]+)""")]
    private static partial Regex IdAttribute();
}
