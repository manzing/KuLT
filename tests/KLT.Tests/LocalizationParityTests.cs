namespace KLT.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

/// <summary>
/// Every UI string lives in five dictionaries. A key added to one language only shows its raw
/// key on screen in the other four, which is exactly what happened with the Convert Studio
/// strip-pattern labels. This test locks the parity so the next string cannot slip through.
/// </summary>
public class LocalizationParityTests
{
    private const string XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static readonly string[] Languages = { "en-US", "fr-FR", "de-DE", "es-ES", "it-IT" };

    [Fact]
    public void AllLanguagesDefineExactlyTheSameKeys()
    {
        string resourcesDirectory = Path.Combine(FindRepositoryRoot(), "src", "KLT.App", "Resources");

        var reference = ReadKeys(Path.Combine(resourcesDirectory, "Strings.en-US.xaml"));
        Assert.True(reference.Count > 200, $"en-US only declares {reference.Count} keys, the dictionary was not read.");

        foreach (string language in Languages)
        {
            var keys = ReadKeys(Path.Combine(resourcesDirectory, $"Strings.{language}.xaml"));

            var missing = reference.Except(keys).OrderBy(k => k, StringComparer.Ordinal).ToList();
            var unexpected = keys.Except(reference).OrderBy(k => k, StringComparer.Ordinal).ToList();

            Assert.True(missing.Count == 0 && unexpected.Count == 0,
                $"{language}: missing [{string.Join(", ", missing)}] / unexpected [{string.Join(", ", unexpected)}]");
        }
    }

    [Fact]
    public void KeyNamesAreUniqueWithinEachDictionary()
    {
        string resourcesDirectory = Path.Combine(FindRepositoryRoot(), "src", "KLT.App", "Resources");

        foreach (string language in Languages)
        {
            var keys = ReadAllKeys(Path.Combine(resourcesDirectory, $"Strings.{language}.xaml"));
            var duplicates = keys.GroupBy(k => k, StringComparer.Ordinal)
                                 .Where(g => g.Count() > 1)
                                 .Select(g => g.Key)
                                 .ToList();

            Assert.True(duplicates.Count == 0, $"{language}: duplicated keys [{string.Join(", ", duplicates)}]");
        }
    }

    private static HashSet<string> ReadKeys(string path) => ReadAllKeys(path).ToHashSet(StringComparer.Ordinal);

    private static List<string> ReadAllKeys(string path)
    {
        Assert.True(File.Exists(path), $"Missing localization dictionary: {path}");

        var document = XDocument.Load(path);
        XNamespace x = XamlNamespace;

        return document.Descendants()
                       .Where(e => e.Name.LocalName == "String")
                       .Select(e => (string?)e.Attribute(x + "Key"))
                       .Where(k => !string.IsNullOrEmpty(k))
                       .Select(k => k!)
                       .ToList();
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "KLT.slnx")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }
        }

        throw new InvalidOperationException("Could not locate KLT.slnx above the test directory.");
    }
}
