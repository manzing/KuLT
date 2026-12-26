namespace KLT.Application.Conversion;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

public sealed class PatternSuggestion
{
    public required string Pattern { get; init; }
    public required string Category { get; init; }
    public required int MatchCount { get; init; }
    public required long MatchedBytes { get; init; }
    public double CoveragePercent { get; init; }
    public double RelevanceScore { get; init; }
}

public sealed class PatternEvaluationResult
{
    public required HashSet<string> MatchedRelativePaths { get; init; }
    public int MatchCount => MatchedRelativePaths.Count;
    public required long MatchedBytes { get; init; }
}

public static partial class SamplePatternHelper
{
    private static readonly char[] TokenSeparators = ['_', '-', ' ', '.', '(', ')', '[', ']'];

    // Matches indexed pairs like Mic_1, Mic-2, Mic3, RR1, Pos_2, Ch4 before simple splitting
    [GeneratedRegex(@"(?<![A-Za-z0-9])([A-Za-z]{1,12}[_-]?\d{1,2})(?![A-Za-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex IndexedTokenRegex();

    // Matches a musical pitch suffix at the end of a stem/chunk (e.g. A#, C#4, Bb3, F4) without
    // stripping plain letters from regular words like "legato" or "decca".
    [GeneratedRegex(@"([A-G](?:#|b)?-?\d|[A-G]#|[A-G]b\d?)$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingUppercaseNoteRegex();

    // Same for lowercase stems during differential bucketing (requires # or digit so "decca" stays intact).
    [GeneratedRegex(@"([a-gA-G](?:#|b)?-?\d|[a-gA-G]#)$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingExplicitNoteRegex();

    private static readonly HashSet<string> PrimaryMicKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "surround", "ambient", "ambience", "amb", "room", "hall", "decca", "tree", "outrigger",
        "overhead", "oh", "stage", "balcony", "gallery", "rear", "far", "wide", "bleed",
        "wet", "dry", "close", "spot", "mid", "main", "front", "direct", "sub", "bottom",
        "top", "inside", "outside", "ribbon", "tube", "condenser", "dynamic", "binaural",
        "ortf", "ab", "xy", "ms", "mix", "alt", "full", "leader", "stereo", "mono"
    };

    private static readonly HashSet<string> SecondaryLayerKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "release", "rel", "tail", "noise", "breath", "key", "pedal", "mech", "mechanical",
        "hammer", "damper", "harmonics", "vibrato", "nonvib", "vib"
    };

    public static List<string> ParsePatterns(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return [];

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var raw in input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (seen.Add(raw))
            {
                result.Add(raw);
            }
        }
        return result;
    }

    public static string NormalizeToWildcardPattern(string? rawFilter)
    {
        if (string.IsNullOrWhiteSpace(rawFilter))
            return string.Empty;

        string trimmed = rawFilter.Trim();
        if (!trimmed.Contains('*') && !trimmed.Contains('?'))
        {
            return $"*{trimmed}*";
        }
        return trimmed;
    }

    public static string FormatPatterns(IEnumerable<string> patterns)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>();
        foreach (var raw in patterns)
        {
            string trimmed = raw.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            if (seen.Add(trimmed))
            {
                ordered.Add(trimmed);
            }
        }
        return string.Join(", ", ordered);
    }

    public static string MergePatterns(string? existingInput, IEnumerable<string> selectedPatterns)
    {
        var combined = ParsePatterns(existingInput);
        combined.AddRange(selectedPatterns);
        return FormatPatterns(combined);
    }

    public static PatternEvaluationResult EvaluateMatches(
        IReadOnlyList<PauseSampleEntry> entries,
        IEnumerable<string> rawPatterns)
    {
        var regexes = PauseContext.CompileRegexes(rawPatterns);
        if (regexes.Count == 0 || entries.Count == 0)
        {
            return new PatternEvaluationResult
            {
                MatchedRelativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                MatchedBytes = 0
            };
        }

        var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long matchedBytes = 0;

        foreach (var entry in entries)
        {
            if (IsMatch(entry, regexes))
            {
                if (matched.Add(entry.RelativePath))
                {
                    matchedBytes += entry.SizeBytes;
                }
            }
        }

        return new PatternEvaluationResult
        {
            MatchedRelativePaths = matched,
            MatchedBytes = matchedBytes
        };
    }

    public static bool IsMatch(PauseSampleEntry entry, IReadOnlyList<Regex> regexes)
    {
        if (regexes.Count == 0) return false;
        string fileName = entry.FileName;
        return regexes.Any(r => r.IsMatch(fileName) || r.IsMatch(entry.RelativePath));
    }

    private sealed class CandidateAccumulator
    {
        public required string Token { get; init; }
        public bool IsFolder { get; set; }
        public bool IsDifferentialVariant { get; set; }
        public bool IsIndexedToken { get; set; }
        public int ApproxHits { get; set; }
        public long ApproxBytes { get; set; }
    }

    /// <summary>
    /// Discovers high-signal exclusion patterns using folder segments, indexed tokens,
    /// CamelCase + trailing-note detachment (e.g. cello1legatoFARA# -> FAR), and sibling
    /// prefix/suffix differential alignment, while filtering out generic >75% noise and duplicates.
    /// </summary>
    public static IReadOnlyList<PatternSuggestion> SuggestPatterns(
        IReadOnlyList<PauseSampleEntry> entries,
        int maxSuggestions = 15)
    {
        if (entries.Count < 2)
            return [];

        var candidates = new Dictionary<string, CandidateAccumulator>(StringComparer.OrdinalIgnoreCase);
        var perEntryTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalCatalogBytes = 0;

        var stems = new List<(string Stem, string Folder, long Size)>(entries.Count);

        foreach (var entry in entries)
        {
            totalCatalogBytes += entry.SizeBytes;
            perEntryTokens.Clear();

            string folder = entry.FolderPath;
            if (!string.IsNullOrEmpty(folder))
            {
                foreach (var segment in folder.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!IsUsefulToken(segment, allowShortKnown: true) || !perEntryTokens.Add(segment)) continue;
                    var acc = GetOrAddCandidate(candidates, segment);
                    acc.IsFolder = true;
                    acc.ApproxHits++;
                    acc.ApproxBytes += entry.SizeBytes;
                }
            }

            string stem = Path.GetFileNameWithoutExtension(entry.FileName);
            stems.Add((stem, folder, entry.SizeBytes));

            // 1. Indexed tokens before splitting (Mic_1, Mic2, RR3, Pos_2)
            foreach (Match m in IndexedTokenRegex().Matches(stem))
            {
                string indexed = m.Groups[1].Value;
                if (!IsUsefulToken(indexed, allowShortKnown: true) || !perEntryTokens.Add(indexed)) continue;
                var acc = GetOrAddCandidate(candidates, indexed);
                acc.IsIndexedToken = true;
                acc.ApproxHits++;
                acc.ApproxBytes += entry.SizeBytes;
            }

            // 2. Separator split + CamelCase/Digit transitions + trailing musical note detachment
            foreach (var rawChunk in stem.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                foreach (var subToken in SplitCamelAndNoteTokens(rawChunk))
                {
                    if (!IsUsefulToken(subToken, allowShortKnown: true) || !perEntryTokens.Add(subToken)) continue;
                    var acc = GetOrAddCandidate(candidates, subToken);
                    acc.ApproxHits++;
                    acc.ApproxBytes += entry.SizeBytes;
                }
            }
        }

        // 3. Sibling prefix/suffix differential alignment (detects glued variants like
        //    cello1legatoclosea# vs cello1legatofara# even without CamelCase or separators)
        var diffVariants = DiscoverDifferentialVariants(stems);
        foreach (var variant in diffVariants)
        {
            var acc = GetOrAddCandidate(candidates, variant);
            acc.IsDifferentialVariant = true;
            if (acc.ApproxHits == 0)
            {
                // Estimate hits cheaply when discovered purely via diff alignment
                acc.ApproxHits = 2;
            }
        }

        // 4. Pre-rank candidates before running exact match evaluation
        int totalCount = entries.Count;
        int minAbsoluteHits = Math.Max(2, totalCount >= 200 ? (int)Math.Ceiling(totalCount * 0.02) : 2);

        var preFiltered = candidates.Values
            .Where(c =>
            {
                if (c.Token.Length < 3 && !c.IsFolder && !c.IsDifferentialVariant && !IsKnownKeyword(c.Token))
                    return false;
                if (!c.IsDifferentialVariant && c.ApproxHits < 2)
                    return false;
                return true;
            })
            .OrderByDescending(c => EstimatePreScore(c, totalCount, totalCatalogBytes))
            .Take(80)
            .ToList();

        // 5. Evaluate exact matches (matching PauseContext.CompileRegexes semantics) and score
        var scored = new List<(PatternSuggestion Suggestion, HashSet<string> MatchedPaths, string Token, bool IsIndexedOrCompound)>();

        foreach (var candidate in preFiltered)
        {
            string pattern = $"*{candidate.Token}*";
            var eval = EvaluateMatches(entries, [pattern]);
            int matchCount = eval.MatchCount;
            double coverage = (double)matchCount / totalCount;

            // Reject too rare or too broad (> 75% of the library)
            if (matchCount < 2 || coverage > 0.75)
                continue;
            if (coverage < 0.02 && matchCount < 10)
                continue;
            if (matchCount < minAbsoluteHits && !candidate.IsFolder && !candidate.IsDifferentialVariant && !IsKnownKeyword(candidate.Token))
                continue;

            double relevance = ComputeRelevanceScore(candidate, coverage, eval.MatchedBytes, totalCatalogBytes);
            string category = DetermineCategory(candidate);

            scored.Add((
                new PatternSuggestion
                {
                    Pattern = pattern,
                    Category = category,
                    MatchCount = matchCount,
                    MatchedBytes = eval.MatchedBytes,
                    CoveragePercent = Math.Round(coverage * 100.0, 1),
                    RelevanceScore = relevance
                },
                eval.MatchedRelativePaths,
                candidate.Token,
                candidate.IsIndexedToken || candidate.Token.Contains('_') || candidate.Token.Contains('-')));
        }

        // 6. Deduplicate near-identical match sets (Jaccard >= 0.90) & drop generic parents
        var ordered = scored
            .OrderByDescending(x => x.Suggestion.RelevanceScore)
            .ThenByDescending(x => x.Suggestion.MatchedBytes)
            .ThenBy(x => x.Token.Length)
            .ToList();

        var accepted = new List<(PatternSuggestion Suggestion, HashSet<string> MatchedPaths, string Token)>();

        foreach (var item in ordered)
        {
            bool duplicateSet = accepted.Any(a => ComputeJaccard(a.MatchedPaths, item.MatchedPaths) >= 0.90);
            if (duplicateSet)
                continue;

            // If this is a broad prefix like *Mic* whose matches are >=90% covered by already-accepted
            // specific children (*Mic1*, *Mic2*, ...), skip the broad parent.
            var childrenMatches = accepted
                .Where(a => !string.Equals(a.Token, item.Token, StringComparison.OrdinalIgnoreCase) &&
                            a.Token.StartsWith(item.Token, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (childrenMatches.Count >= 2)
            {
                var union = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var child in childrenMatches)
                {
                    union.UnionWith(child.MatchedPaths);
                }
                if (ComputeOverlapRatio(union, item.MatchedPaths) >= 0.90)
                    continue;
            }

            accepted.Add((item.Suggestion, item.MatchedPaths, item.Token));
            if (accepted.Count >= maxSuggestions)
                break;
        }

        return accepted.Select(a => a.Suggestion).ToList();
    }

    private static IEnumerable<string> SplitCamelAndNoteTokens(string rawChunk)
    {
        if (string.IsNullOrWhiteSpace(rawChunk))
            yield break;

        // First detach trailing musical note (e.g. cello1legatoFARA# -> cello1legatoFAR)
        string working = rawChunk;
        var noteMatch = TrailingUppercaseNoteRegex().Match(working);
        if (noteMatch.Success && noteMatch.Index >= 2)
        {
            working = working[..noteMatch.Index];
        }

        // Split on CamelCase and letter/digit transitions
        int start = 0;
        for (int i = 1; i < working.Length; i++)
        {
            char prev = working[i - 1];
            char curr = working[i];

            bool isCamelBoundary = char.IsLower(prev) && char.IsUpper(curr);
            bool isDigitBoundary = char.IsDigit(prev) != char.IsDigit(curr);

            // Also split an upper-case run before Upper+Lower (e.g. FARLegato -> FAR | Legato)
            bool isAcronymEnd = i + 1 < working.Length &&
                                char.IsUpper(prev) &&
                                char.IsUpper(curr) &&
                                char.IsLower(working[i + 1]);

            if (isCamelBoundary || isDigitBoundary || isAcronymEnd)
            {
                if (i > start)
                    yield return working[start..i];
                start = i;
            }
        }

        if (start < working.Length)
        {
            yield return working[start..];
        }
    }

    private static HashSet<string> DiscoverDifferentialVariants(List<(string Stem, string Folder, long Size)> stems)
    {
        var variants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (stems.Count < 2)
            return variants;

        // Bucket by (Folder, prefix4, suffix2) so siblings like cello1legatoclosea# and cello1legatofara#
        // meet directly in the same small bucket even if sorted far apart.
        var buckets = new Dictionary<(string Folder, string Prefix, string Suffix), List<string>>();

        foreach (var (stem, folder, _) in stems)
        {
            if (stem.Length < 6) continue;

            // Strip trailing octave digit / explicit note so C4 vs A#3 can also align when needed,
            // AND keep raw stem bucketed by its last 2 chars.
            string p4 = stem[..4].ToLowerInvariant();
            string s2 = stem[^2..].ToLowerInvariant();
            var key = (folder, p4, s2);
            if (!buckets.TryGetValue(key, out var list))
            {
                list = [];
                buckets[key] = list;
            }
            if (list.Count < 16)
            {
                list.Add(stem);
            }

            // Secondary bucket after stripping explicit note suffix (# or digit)
            var noteMatch = TrailingExplicitNoteRegex().Match(stem);
            if (noteMatch.Success && noteMatch.Index >= 5)
            {
                string noNote = stem[..noteMatch.Index];
                var noNoteKey = (folder, noNote[..4].ToLowerInvariant(), noNote[^2..].ToLowerInvariant());
                if (!buckets.TryGetValue(noNoteKey, out var list2))
                {
                    list2 = [];
                    buckets[noNoteKey] = list2;
                }
                if (list2.Count < 16)
                {
                    list2.Add(noNote);
                }
            }
        }

        int bucketLimit = 0;
        foreach (var bucket in buckets.Values)
        {
            if (bucket.Count < 2) continue;
            if (++bucketLimit > 400) break;

            int cap = Math.Min(bucket.Count, 12);
            for (int i = 0; i < cap; i++)
            {
                for (int j = i + 1; j < cap; j++)
                {
                    ExtractDiffPair(bucket[i], bucket[j], variants);
                }
            }
        }

        return variants;
    }

    private static void ExtractDiffPair(string a, string b, HashSet<string> variants)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
            return;

        int minLen = Math.Min(a.Length, b.Length);
        int prefix = 0;
        while (prefix < minLen && char.ToUpperInvariant(a[prefix]) == char.ToUpperInvariant(b[prefix]))
        {
            prefix++;
        }

        int suffix = 0;
        while (suffix < minLen - prefix &&
               char.ToUpperInvariant(a[a.Length - 1 - suffix]) == char.ToUpperInvariant(b[b.Length - 1 - suffix]))
        {
            suffix++;
        }

        if (prefix < 4 && suffix < 4)
            return;

        string diffA = a[prefix..(a.Length - suffix)].Trim(TokenSeparators);
        string diffB = b[prefix..(b.Length - suffix)].Trim(TokenSeparators);

        if (IsUsefulDiffToken(diffA) && IsUsefulDiffToken(diffB))
        {
            variants.Add(diffA);
            variants.Add(diffB);
        }
    }

    private static bool IsUsefulDiffToken(string token)
    {
        if (token.Length is < 2 or > 24) return false;
        if (token.All(char.IsDigit)) return false;
        if (IsMusicalNoteToken(token)) return false;
        return token.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-');
    }

    private static double EstimatePreScore(CandidateAccumulator c, int totalCount, long totalBytes)
    {
        double ratio = Math.Min(1.0, (double)c.ApproxHits / Math.Max(1, totalCount));
        double partition = ratio > 0.78 ? 0.1 : Math.Max(0.15, 1.0 - Math.Abs(ratio - 0.30) / 0.55);
        double bonus = (c.IsFolder ? 0.45 : 0.0)
                     + (c.IsDifferentialVariant ? 0.50 : 0.0)
                     + (PrimaryMicKeywords.Contains(c.Token) ? 0.55 : SecondaryLayerKeywords.Contains(c.Token) ? 0.25 : 0.0)
                     + (c.IsIndexedToken ? 0.20 : 0.0);
        double byteBonus = totalBytes > 0 ? 0.20 * Math.Min(1.0, (double)c.ApproxBytes / totalBytes) : 0.0;
        return partition + bonus + byteBonus;
    }

    private static double ComputeRelevanceScore(
        CandidateAccumulator candidate,
        double coverage,
        long matchedBytes,
        long totalCatalogBytes)
    {
        // Peak partition score around 15% - 50% coverage (typical mic/layer split)
        double partitionScore = Math.Max(0.15, 1.0 - Math.Abs(coverage - 0.30) / 0.50);

        double structuralBonus = 0.0;
        if (candidate.IsFolder) structuralBonus += 0.45;
        if (candidate.IsDifferentialVariant) structuralBonus += 0.45;
        if (candidate.IsIndexedToken) structuralBonus += 0.20;

        if (PrimaryMicKeywords.Contains(candidate.Token))
        {
            structuralBonus += 0.55;
        }
        else if (SecondaryLayerKeywords.Contains(candidate.Token))
        {
            structuralBonus += 0.25;
        }
        else if (candidate.Token.Length <= 3 && !candidate.IsFolder && !candidate.IsDifferentialVariant)
        {
            structuralBonus -= 0.25;
        }

        double weightBonus = totalCatalogBytes > 0
            ? 0.25 * ((double)matchedBytes / totalCatalogBytes)
            : 0.0;

        return partitionScore + structuralBonus + weightBonus;
    }

    private static string DetermineCategory(CandidateAccumulator candidate)
    {
        if (PrimaryMicKeywords.Contains(candidate.Token))
            return candidate.IsFolder ? "Folder / Mic" : "Mic / Layer";
        if (candidate.IsFolder)
            return "Folder";
        if (candidate.IsDifferentialVariant)
            return "Variant";
        if (candidate.IsIndexedToken)
            return "Layer / RR";
        if (SecondaryLayerKeywords.Contains(candidate.Token))
            return "Layer";
        return "Token";
    }

    private static double ComputeJaccard(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0.0;
        int intersection = 0;
        var smaller = a.Count <= b.Count ? a : b;
        var larger = a.Count <= b.Count ? b : a;
        foreach (var item in smaller)
        {
            if (larger.Contains(item)) intersection++;
        }
        int union = a.Count + b.Count - intersection;
        return union == 0 ? 0.0 : (double)intersection / union;
    }

    private static double ComputeOverlapRatio(HashSet<string> subsetOrUnion, HashSet<string> target)
    {
        if (target.Count == 0) return 0.0;
        int intersection = 0;
        foreach (var item in target)
        {
            if (subsetOrUnion.Contains(item)) intersection++;
        }
        return (double)intersection / target.Count;
    }

    private static CandidateAccumulator GetOrAddCandidate(
        Dictionary<string, CandidateAccumulator> candidates,
        string token)
    {
        if (!candidates.TryGetValue(token, out var acc))
        {
            acc = new CandidateAccumulator { Token = token };
            candidates[token] = acc;
        }
        return acc;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "—";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int idx = 0;
        while (value >= 1024.0 && idx < units.Length - 1)
        {
            value /= 1024.0;
            idx++;
        }
        return idx == 0 ? $"{value:0} {units[idx]}" : $"{value:0.##} {units[idx]}";
    }

    private static bool IsKnownKeyword(string token) =>
        PrimaryMicKeywords.Contains(token) || SecondaryLayerKeywords.Contains(token);

    private static bool IsUsefulToken(string token, bool allowShortKnown = false)
    {
        if (token.Length > 40) return false;
        if (token.Length < 2) return false;
        if (token.Length == 2 && !(allowShortKnown && IsKnownKeyword(token))) return false;
        if (token.All(char.IsDigit)) return false;
        if (IsMusicalNoteToken(token)) return false;
        return true;
    }

    private static bool IsMusicalNoteToken(string token)
    {
        if (token.Length is < 2 or > 5) return false;

        // Standard note: C3, F#2, Bb4, D-1, A#
        char note = char.ToUpperInvariant(token[0]);
        if (note is >= 'A' and <= 'G')
        {
            int pos = 1;
            if (pos < token.Length && (token[pos] == '#' || token[pos] == 'b' || token[pos] == 'B'))
                pos++;
            if (pos == token.Length && pos == 2 && token[1] == '#')
                return true; // A#, C#, etc.
            if (pos < token.Length && int.TryParse(token[pos..], out int octave) && octave is >= -2 and <= 9)
                return true;
        }

        // German sharp/flat names: Cis3, Dis4, Fis2, Gis1, Ais2, Des3, Ges2
        if (token.Length >= 3)
        {
            string lower = token.ToLowerInvariant();
            if ((lower.StartsWith("cis") || lower.StartsWith("dis") || lower.StartsWith("fis") ||
                 lower.StartsWith("gis") || lower.StartsWith("ais") || lower.StartsWith("des") ||
                 lower.StartsWith("ges") || lower.StartsWith("ces") || lower.StartsWith("fes")) &&
                (lower.Length == 3 || (int.TryParse(lower[3..], out int oct) && oct is >= -2 and <= 9)))
            {
                return true;
            }
        }

        return false;
    }
}
