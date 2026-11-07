namespace KLT.Application.Conversion;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

public enum PauseAction
{
    Proceed,
    Cancel
}

public sealed class PauseResult
{
    public PauseAction Action { get; init; } = PauseAction.Proceed;

    public static PauseResult Proceed() => new() { Action = PauseAction.Proceed };
    public static PauseResult Cancel() => new() { Action = PauseAction.Cancel };
}

public sealed class PauseContext
{
    public required string LibraryName { get; init; }
    public required string StagingDirectory { get; init; }
    public required int TotalUnpackedFiles { get; init; }

    public int RemainingAudioCount { get; private set; }
    public IReadOnlyList<string> CurrentAudioFiles { get; private set; } = Array.Empty<string>();

    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public PauseContext(string libraryName, string stagingDirectory, int totalUnpackedFiles)
    {
        LibraryName = libraryName;
        StagingDirectory = stagingDirectory;
        TotalUnpackedFiles = totalUnpackedFiles;
        RefreshCurrentAudioFiles();
    }

    public void RefreshCurrentAudioFiles()
    {
        if (Directory.Exists(StagingDirectory))
        {
            CurrentAudioFiles = Directory.GetFiles(StagingDirectory, "*.*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".ncw", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                .ToList();
            RemainingAudioCount = CurrentAudioFiles.Count;
        }
        else
        {
            CurrentAudioFiles = Array.Empty<string>();
            RemainingAudioCount = 0;
        }
    }

    public static List<Regex> CompileRegexes(IEnumerable<string> rawPatterns)
    {
        var regexes = new List<Regex>();
        foreach (var raw in rawPatterns)
        {
            var p = raw.Trim();
            if (string.IsNullOrWhiteSpace(p)) continue;

            if (!p.Contains('*') && !p.Contains('?'))
            {
                p = $"*{p}*";
            }

            string regexPattern = "^" + Regex.Escape(p)
                .Replace(@"\*", ".*")
                .Replace(@"\?", ".") + "$";

            regexes.Add(new Regex(regexPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }
        return regexes;
    }

    /// <summary>
    /// Returns audio samples in staging matching the provided patterns without deleting them.
    /// </summary>
    public IReadOnlyList<string> GetMatchingFiles(IEnumerable<string> rawPatterns)
    {
        var regexes = CompileRegexes(rawPatterns);
        if (regexes.Count == 0) return Array.Empty<string>();

        var matches = new List<string>();
        foreach (var file in CurrentAudioFiles)
        {
            string fileName = Path.GetFileName(file);
            string relPath = Path.GetRelativePath(StagingDirectory, file);
            if (regexes.Any(r => r.IsMatch(fileName) || r.IsMatch(relPath)))
            {
                matches.Add(file);
            }
        }
        return matches;
    }

    /// <summary>
    /// Deletes audio samples in staging matching the provided patterns (e.g. "Surround", "*Mic3*").
    /// </summary>
    public int DeleteMatchingFiles(IEnumerable<string> rawPatterns)
    {
        var regexes = CompileRegexes(rawPatterns);
        if (regexes.Count == 0) return 0;

        int deleted = 0;
        foreach (var file in CurrentAudioFiles.ToList())
        {
            string fileName = Path.GetFileName(file);
            string relPath = Path.GetRelativePath(StagingDirectory, file);

            bool matches = regexes.Any(r => r.IsMatch(fileName) || r.IsMatch(relPath));
            if (matches)
            {
                try
                {
                    File.Delete(file);
                    deleted++;
                }
                catch { }
            }
        }

        RefreshCurrentAudioFiles();
        return deleted;
    }
}
