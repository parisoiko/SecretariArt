using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SecretariArt.Tests.Services;

// The site's words in two languages (Greek milestone): every English .resx has a Greek twin (.el.resx) with the same
// keys, none empty, the same {0} placeholders, and both forms of every count (Key.One with Key.Other). The compiler
// can't see a missing Greek word; this test can. Server (src/SecretariArt/Resources) and browser
// (src/SecretariArt.Client/Resources) both.
public partial class GreekResourcesTests
{
    // The repository, found from this file's own path when it was compiled: the tests run from a copy elsewhere.
    private static string Repository([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    public static TheoryData<string> EnglishFiles()
    {
        var files = new TheoryData<string>();
        foreach (string project in new[] { "SecretariArt", "SecretariArt.Client" })
        {
            foreach (string file in Directory.GetFiles(Path.Combine(Repository(), "src", project, "Resources"), "*.resx")
                         .Where(f => !f.EndsWith(".el.resx", StringComparison.OrdinalIgnoreCase)).Order())
            {
                files.Add(Path.GetRelativePath(Repository(), file));
            }
        }
        return files;
    }

    private static Dictionary<string, string> Read(string path) =>
        XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex Placeholder();

    private static string[] Placeholders(string text) =>
        Placeholder().Matches(text).Select(m => m.Groups[1].Value).Distinct().Order().ToArray();

    [Fact]
    public void BothProjects_HaveTheirWordsInResourceFiles()
    {
        string[] files = EnglishFiles().Cast<object[]>().Select(row => (string)row[0]).ToArray();

        Assert.Contains(files, f => f.EndsWith(Path.Combine("SecretariArt", "Resources", "SharedText.resx")));
        Assert.Contains(files, f => f.EndsWith(Path.Combine("SecretariArt.Client", "Resources", "MembersText.resx")));
    }

    [Theory]
    [MemberData(nameof(EnglishFiles))]
    public void EveryEnglishWord_HasItsGreek_WithTheSamePlaceholders(string file)
    {
        string english = Path.Combine(Repository(), file);
        string greek = Path.ChangeExtension(english, ".el.resx");
        Assert.True(File.Exists(greek), $"{file} has no Greek twin ({Path.GetFileName(greek)}).");

        Dictionary<string, string> en = Read(english), el = Read(greek);

        Assert.Empty(en.Keys.Except(el.Keys).Select(k => $"{k}: no Greek"));
        Assert.Empty(el.Keys.Except(en.Keys).Select(k => $"{k}: Greek with no English"));
        Assert.Empty(en.Where(e => string.IsNullOrWhiteSpace(e.Value)).Select(e => $"{e.Key}: empty English"));
        Assert.Empty(el.Where(e => string.IsNullOrWhiteSpace(e.Value)).Select(e => $"{e.Key}: empty Greek"));
        Assert.Empty(en.Keys.Intersect(el.Keys)
            .Where(k => !Placeholders(en[k]).SequenceEqual(Placeholders(el[k])))
            .Select(k => $"{k}: English has {{{string.Join("}, {", Placeholders(en[k]))}}}, Greek {{{string.Join("}, {", Placeholders(el[k]))}}}"));
    }

    [Theory]
    [MemberData(nameof(EnglishFiles))]
    public void EveryCount_HasBothForms(string file)
    {
        HashSet<string> keys = Read(Path.Combine(Repository(), file)).Keys.ToHashSet();

        Assert.Empty(keys.Where(k => k.EndsWith(".One")).Where(k => !keys.Contains(k[..^".One".Length] + ".Other"))
            .Select(k => $"{k}: no .Other"));
        Assert.Empty(keys.Where(k => k.EndsWith(".Other")).Where(k => !keys.Contains(k[..^".Other".Length] + ".One"))
            .Select(k => $"{k}: no .One"));
    }

    // An injected localizer and the name it goes by: "@inject IStringLocalizer<AdminText> T", or a constructor's
    // "IStringLocalizer<AccountText> text" (a service may have two, one per area: Greek step 4).
    [GeneratedRegex(@"IStringLocalizer<(\w+)>\s+(\w+)")]
    private static partial Regex Injected();

    // A key-shaped string literal: "Nav.Home", "Admin.Section.Members", "Error.TooMany.Text".
    [GeneratedRegex(@"""([A-Z][A-Za-z]*(?:\.[A-Z][A-Za-z]*)+)""")]
    private static partial Regex KeyLiteral();

    // A key read without a localizer, by its area's type: ResourceText.Get<AdminText>("Clash.Class", …) (the server's
    // files), Words.Format<RulesText>("Summary.Classes", …) (the files of the project the code is in), .Plural too.
    [GeneratedRegex(@"\b(ResourceText|Words)\.(?:Get|Format|Plural)<(?:\w+\.)*(\w+)>\(\s*(""[^""]*"")")]
    private static partial Regex DirectCall();

    // What a localizer call asks for: T["…"], T["…", n], T[cond ? "…" : "…"], T.Plural("…", n); name is the localizer's.
    private static Regex LocalizerCall(string name) =>
        new($@"\b{Regex.Escape(name)}(?:\[|\.Plural\()([^\]\)]*)");

    // Code that names its area some other way than @inject (AdminSections: the sidebar's labels are SharedText keys).
    private static readonly Dictionary<string, string> AreaOf = new()
    {
        [Path.Combine("Components", "Layout", "AdminSections.cs")] = "SharedText",
    };

    // Every key the code asks for exists in its area's .resx: a typo ("Nav.Hmoe") would otherwise show the key itself
    // on the page, in both languages, and no test would notice. Each .razor or .cs file that injects an
    // IStringLocalizer<Area> (or is listed above) is read for key-shaped literals in that localizer's calls, by the name
    // it was injected as; a counted key (T.Plural) is found as its .One form.
    [Fact]
    public void EveryKeyTheCodeAsksFor_IsInItsResourceFile()
    {
        var problems = new List<string>();
        int checkedKeys = 0;
        foreach (string project in new[] { "SecretariArt", "SecretariArt.Client" })
        {
            string root = Path.Combine(Repository(), "src", project);
            IEnumerable<string> files = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".razor") || f.EndsWith(".cs"))
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                            !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
            foreach (string file in files)
            {
                string code = File.ReadAllText(file);
                // AdminSections holds nothing but keys; elsewhere, what goes into each localizer's […] or .Plural(…).
                var asked = new List<(string Root, string Area, IEnumerable<string> Texts)>();
                if (AreaOf.GetValueOrDefault(Path.GetRelativePath(root, file)) is string listed)
                {
                    asked.Add((root, listed, [code]));
                }
                foreach ((string area, string name) in Injected().Matches(code).Select(m => (m.Groups[1].Value, m.Groups[2].Value)).Distinct())
                {
                    asked.Add((root, area, LocalizerCall(name).Matches(code).Select(c => c.Groups[1].Value).ToList()));
                }
                foreach (Match call in DirectCall().Matches(code))
                {
                    string where = call.Groups[1].Value == "ResourceText" ? Path.Combine(Repository(), "src", "SecretariArt") : root;
                    asked.Add((where, call.Groups[2].Value, [call.Groups[3].Value]));
                }
                foreach ((string areaRoot, string area, IEnumerable<string> texts) in asked)
                {
                    string resx = Path.Combine(areaRoot, "Resources", area + ".resx");
                    Assert.True(File.Exists(resx), $"{file} asks for {area}, which has no {resx}.");
                    HashSet<string> keys = Read(resx).Keys.ToHashSet();
                    foreach (string key in texts.SelectMany(a => KeyLiteral().Matches(a)).Select(k => k.Groups[1].Value).Distinct())
                    {
                        checkedKeys++;
                        if (!keys.Contains(key) && !keys.Contains(key + SecretariArt.Client.Text.Plurals.One))
                        {
                            problems.Add($"{Path.GetFileName(file)}: \"{key}\" isn't in {area}.resx");
                        }
                    }
                }
            }
        }

        Assert.Empty(problems);
        Assert.True(checkedKeys > 400, $"Only {checkedKeys} keys found: is the scan still finding the code?");
    }

    // A Greek file no English file stands behind would never be used.
    [Fact]
    public void EveryGreekFile_HasAnEnglishOne()
    {
        foreach (string project in new[] { "SecretariArt", "SecretariArt.Client" })
        {
            foreach (string greek in Directory.GetFiles(Path.Combine(Repository(), "src", project, "Resources"), "*.el.resx"))
            {
                Assert.True(File.Exists(greek[..^".el.resx".Length] + ".resx"), $"{greek} has no English file.");
            }
        }
    }
}
