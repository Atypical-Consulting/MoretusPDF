using System.Text.RegularExpressions;
using System.Xml.Linq;
using MoretusPDF.Demo.Documents.Samples;
using MoretusPDF.Demo.Tests.Site;

namespace MoretusPDF.Demo.Tests.Shell;

/// <summary>
/// The rules every interface string follows, checked on the resx files under demo/MoretusPDF.Demo/Resources.
/// <list type="bullet">
/// <item>A component's strings live in the file that mirrors its path: Pages/Merge.razor reads
/// Resources/Pages/Merge.resx (Layout/..., Components/..., Services/ToolCatalog.cs likewise) through
/// <c>@inject IStringLocalizer&lt;Merge&gt; L</c>; words many components share live in Resources/SharedText.resx,
/// read through <c>@inject IStringLocalizer&lt;SharedText&gt; S</c>. Always the names <c>L</c> and <c>S</c>, always a
/// literal key (<c>L["Files.Heading"]</c>, <c>L["Rows.Other", count]</c>): that is what this test finds.</item>
/// <item>The neutral file holds the English; <c>X.fr.resx</c> and <c>X.nl.resx</c> hold exactly the same keys, none
/// empty, with the same <c>{0}</c>-style placeholders. Keys are dotted ASCII (<c>Merge.Title</c>).</item>
/// <item>A French or Dutch value equal to the English one is a forgotten translation, unless the key's comment
/// contains <c>keep</c> (a product name, "PDF", "Ctrl K"...).</item>
/// <item>Every key is used by a literal lookup, unless its comment in the neutral file contains <c>dynamic</c>: the
/// key is built at run time (a category or sample id), so no literal names it.</item>
/// </list>
/// </summary>
public sealed partial class ResourceCompletenessTests
{
    private const string SharedFile = "SharedText.resx";

    private static readonly string[] Translations = ["fr", "nl"];

    private static string ResourcesDirectory => Path.Combine(SiteFiles.AppDirectory, "Resources");

    [Fact]
    public void The_shared_file_exists_and_every_resource_file_is_a_neutral_file_or_one_of_its_translations()
    {
        Assert.Contains(Path.Combine(ResourcesDirectory, SharedFile), NeutralFiles());
        foreach (string file in Directory.GetFiles(ResourcesDirectory, "*.resx", SearchOption.AllDirectories))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (!name.Contains('.', StringComparison.Ordinal))
            {
                continue;
            }

            string culture = Path.GetExtension(name).TrimStart('.');
            Assert.True(Translations.Contains(culture), $"{Relative(file)}: an unknown culture \"{culture}\"");
            Assert.True(File.Exists(Path.ChangeExtension(Path.ChangeExtension(file, null), ".resx")), $"{Relative(file)} has no neutral file");
        }
    }

    [Fact]
    public void Every_neutral_file_has_a_french_and_a_dutch_file_with_the_same_keys()
    {
        foreach (string neutral in NeutralFiles())
        {
            string[] keys = [.. Read(neutral).Keys.Order(StringComparer.Ordinal)];
            Assert.NotEmpty(keys);
            foreach (string key in keys)
            {
                Assert.Matches(KeyPattern(), key);
            }

            foreach (string culture in Translations)
            {
                string translated = TranslationOf(neutral, culture);
                Assert.True(File.Exists(translated), $"{Relative(translated)} is missing");
                ICollection<string> translatedKeys = Read(translated).Keys;
                string[] missing = [.. keys.Except(translatedKeys, StringComparer.Ordinal)];
                string[] extra = [.. translatedKeys.Except(keys, StringComparer.Ordinal)];
                Assert.True(
                    missing.Length == 0 && extra.Length == 0,
                    $"{Relative(translated)}: missing [{string.Join(", ", missing)}], not in the English [{string.Join(", ", extra)}]");
            }
        }
    }

    [Fact]
    public void No_value_is_empty()
    {
        foreach (string file in Directory.GetFiles(ResourcesDirectory, "*.resx", SearchOption.AllDirectories))
        {
            foreach ((string key, Entry entry) in Read(file))
            {
                Assert.False(string.IsNullOrWhiteSpace(entry.Value), $"{Relative(file)}: {key} is empty");
            }
        }
    }

    [Fact]
    public void Placeholders_match_the_english()
    {
        foreach ((string neutral, string culture, string key, Entry english, Entry translation) in Pairs())
        {
            Assert.True(
                Placeholders(english.Value).SequenceEqual(Placeholders(translation.Value)),
                $"{Relative(neutral)} ({culture}): {key} has other placeholders than the English \"{english.Value}\"");
        }
    }

    [Fact]
    public void A_translation_equal_to_the_english_is_marked_keep()
    {
        foreach ((string neutral, string culture, string key, Entry english, Entry translation) in Pairs())
        {
            bool kept = Says(english.Comment, "keep") || Says(translation.Comment, "keep");
            Assert.True(
                kept || !string.Equals(english.Value, translation.Value, StringComparison.Ordinal),
                $"{Relative(neutral)} ({culture}): {key} is the English \"{english.Value}\" (a comment \"keep\" marks it on purpose)");
        }
    }

    [Fact]
    public void Every_lookup_exists_in_the_file_of_its_component()
    {
        HashSet<string> shared = [.. Read(Path.Combine(ResourcesDirectory, SharedFile)).Keys];
        foreach ((string source, string localizer, string key) in Lookups())
        {
            if (localizer == "S")
            {
                Assert.True(shared.Contains(key), $"{Relative(source)}: S[\"{key}\"] is not in {SharedFile}");
                continue;
            }

            string resx = ResourceFileOf(source);
            Assert.True(File.Exists(resx), $"{Relative(source)} uses L but {Relative(resx)} does not exist");
            Assert.True(Read(resx).ContainsKey(key), $"{Relative(source)}: L[\"{key}\"] is not in {Relative(resx)}");
        }
    }

    [Fact]
    public void Every_key_is_used()
    {
        (string Source, string Localizer, string Key)[] lookups = [.. Lookups()];
        string shared = Path.Combine(ResourcesDirectory, SharedFile);
        foreach (string neutral in NeutralFiles())
        {
            HashSet<string> used = neutral == shared
                ? [.. lookups.Where(lookup => lookup.Localizer == "S").Select(lookup => lookup.Key)]
                : [.. lookups.Where(lookup => lookup.Localizer == "L" && ResourceFileOf(lookup.Source) == neutral).Select(lookup => lookup.Key)];
            foreach ((string key, Entry entry) in Read(neutral))
            {
                Assert.True(
                    used.Contains(key) || Says(entry.Comment, "dynamic"),
                    $"{Relative(neutral)}: {key} is never looked up (a comment \"dynamic\" marks a key built at run time)");
            }
        }
    }

    private sealed record Entry(string Value, string? Comment);

    private static string[] NeutralFiles() =>
        [.. Directory.GetFiles(ResourcesDirectory, "*.resx", SearchOption.AllDirectories)
            .Where(file => !Path.GetFileNameWithoutExtension(file).Contains('.', StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];

    private static string TranslationOf(string neutral, string culture) => Path.ChangeExtension(neutral, $".{culture}.resx");

    private static Dictionary<string, Entry> Read(string file) =>
        XDocument.Load(file).Root!.Elements("data").ToDictionary(
            data => (string?)data.Attribute("name") ?? "",
            data => new Entry((string?)data.Element("value") ?? "", (string?)data.Element("comment")),
            StringComparer.Ordinal);

    /// <summary>Every key of every neutral file with its French and Dutch value (the key sets are checked apart).</summary>
    private static IEnumerable<(string Neutral, string Culture, string Key, Entry English, Entry Translation)> Pairs()
    {
        foreach (string neutral in NeutralFiles())
        {
            Dictionary<string, Entry> english = Read(neutral);
            foreach (string culture in Translations)
            {
                string file = TranslationOf(neutral, culture);
                Dictionary<string, Entry> translated = File.Exists(file) ? Read(file) : [];
                foreach ((string key, Entry entry) in english)
                {
                    if (translated.TryGetValue(key, out Entry? translation))
                    {
                        yield return (neutral, culture, key, entry, translation);
                    }
                }
            }
        }
    }

    private static string[] Placeholders(string value) =>
        [.. PlaceholderPattern().Matches(value).Select(match => match.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    private static bool Says(string? comment, string word) => comment?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Every literal <c>L["Key"]</c> or <c>S["Key"]</c> (arguments allowed) in the app's .razor and .cs files.</summary>
    private static IEnumerable<(string Source, string Localizer, string Key)> Lookups() =>
        SourceFiles().SelectMany(source => LookupPattern().Matches(File.ReadAllText(source))
            .Select(match => (source, match.Groups["localizer"].Value, match.Groups["key"].Value)));

    private static IEnumerable<string> SourceFiles()
    {
        string app = SiteFiles.AppDirectory;
        return Directory.EnumerateFiles(app, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".razor", StringComparison.Ordinal) || file.EndsWith(".cs", StringComparison.Ordinal))
            .Where(file => Path.GetRelativePath(app, file).Split(Path.DirectorySeparatorChar)[0] is not ("bin" or "obj" or "Resources"));
    }

    /// <summary>Pages/Merge.razor (or Merge.razor.cs) reads Resources/Pages/Merge.resx; Services/ToolCatalog.cs reads Resources/Services/ToolCatalog.resx.</summary>
    private static string ResourceFileOf(string source)
    {
        string relative = Path.GetRelativePath(SiteFiles.AppDirectory, source);
        foreach (string extension in new[] { ".razor.cs", ".razor", ".cs" })
        {
            if (relative.EndsWith(extension, StringComparison.Ordinal))
            {
                relative = relative[..^extension.Length];
                break;
            }
        }

        return Path.Combine(ResourcesDirectory, relative + ".resx");
    }

    private static string Relative(string file) => Path.GetRelativePath(SiteFiles.AppDirectory, file);

    [GeneratedRegex("""\b(?<localizer>[LS])\[\s*"(?<key>[^"\\]*)"\s*[\],]""")]
    private static partial Regex LookupPattern();

    [GeneratedRegex(@"\{\d+(?:[,:][^{}]*)?\}")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)*$")]
    private static partial Regex KeyPattern();

    // Pages/Gallery.razor builds its keys from the sample ids (Sample.<id>.Title...), so no literal lookup names them and
    // Every_lookup_exists_in_the_file_of_its_component cannot see a sample without its texts.
    [Fact]
    public void Every_gallery_sample_has_its_texts_in_every_language()
    {
        string neutral = Path.Combine(ResourcesDirectory, "Pages", "Gallery.resx");
        string[] files = [neutral, .. Translations.Select(culture => TranslationOf(neutral, culture))];
        foreach (string file in files)
        {
            Dictionary<string, Entry> entries = Read(file);
            string[] missing =
            [
                .. SampleCatalog.All
                    .SelectMany(sample => new[] { "Title", "Description", "Feature" }.Select(field => $"Sample.{sample.Id}.{field}"))
                    .Where(key => !entries.ContainsKey(key)),
            ];
            Assert.True(missing.Length == 0, $"{Relative(file)}: missing [{string.Join(", ", missing)}]");
        }
    }
}
