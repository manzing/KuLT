namespace KLT.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KLT.App.ViewModels;
using KLT.Application.Conversion;
using NKXTool.Core;
using NKXTool.Core.Containers.Nkx;
using Xunit;

public class SamplePatternBrowserTests
{
    [Fact]
    public async Task SampleCatalogService_ListsArchiveAndLooseSamplesInMemory()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_CatalogTest_{Guid.NewGuid():N}");
        string srcDir = Path.Combine(tempRoot, "SourceLib");
        string packStaging = Path.Combine(tempRoot, "PackStaging");

        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(packStaging, "Samples", "Surround"));
        Directory.CreateDirectory(Path.Combine(packStaging, "Samples", "Close"));

        byte[] ncwBytes = DummyAssetProvider.GetDummyNcwBytes(2);
        File.WriteAllBytes(Path.Combine(packStaging, "Samples", "Surround", "Vln_Surround_C4.ncw"), ncwBytes);
        File.WriteAllBytes(Path.Combine(packStaging, "Samples", "Close", "Vln_Close_C4.ncw"), ncwBytes);
        File.WriteAllText(Path.Combine(packStaging, "Samples", "readme.txt"), "non-audio");

        await NkxArchiveWriter.PackAsync(new NkxArchiveWriter.PackOptions
        {
            SourcePathOrFileList = packStaging,
            OutputFilePath = Path.Combine(srcDir, "Strings.nkx")
        });

        File.WriteAllBytes(Path.Combine(srcDir, "Bonus_Room_C4.ncw"), ncwBytes);

        try
        {
            var catalog = await SampleCatalogService.ListAudioSamplesAsync(srcDir);

            Assert.Equal(3, catalog.Count);
            Assert.Contains(catalog, e => e.FileName == "Vln_Surround_C4.ncw" && e.SourceContainer == "Strings.nkx" && e.SizeBytes == ncwBytes.Length);
            Assert.Contains(catalog, e => e.FileName == "Vln_Close_C4.ncw" && e.SourceContainer == "Strings.nkx");
            Assert.Contains(catalog, e => e.FileName == "Bonus_Room_C4.ncw" && e.SourceContainer == "Loose" && e.SizeBytes == ncwBytes.Length);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public void SamplePatternHelper_SuggestsRecurringTokensAndEvaluatesMatches()
    {
        var entries = new List<PauseSampleEntry>
        {
            new() { RelativePath = @"Samples\Close\Cello_Close_C3.ncw", SizeBytes = 1000, SourceContainer = "Lib.nkx" },
            new() { RelativePath = @"Samples\Close\Cello_Close_D3.ncw", SizeBytes = 1200, SourceContainer = "Lib.nkx" },
            new() { RelativePath = @"Samples\Surround\Cello_Surround_C3.ncw", SizeBytes = 2000, SourceContainer = "Lib.nkx" },
            new() { RelativePath = @"Samples\Surround\Cello_Surround_D3.ncw", SizeBytes = 2500, SourceContainer = "Lib.nkx" }
        };

        var suggestions = SamplePatternHelper.SuggestPatterns(entries);

        Assert.Contains(suggestions, s => s.Pattern == "*Surround*" && s.MatchCount == 2 && s.MatchedBytes == 4500);
        Assert.Contains(suggestions, s => s.Pattern == "*Close*" && s.MatchCount == 2 && s.MatchedBytes == 2200);
        // Tokens matching 100% of files (Samples, Cello) must be excluded
        Assert.DoesNotContain(suggestions, s => s.Pattern == "*Samples*");
        Assert.DoesNotContain(suggestions, s => s.Pattern == "*Cello*");

        var eval = SamplePatternHelper.EvaluateMatches(entries, ["*Surround*"]);
        Assert.Equal(2, eval.MatchCount);
        Assert.Equal(4500, eval.MatchedBytes);

        string merged = SamplePatternHelper.MergePatterns("*Surround*", ["*surround*", "*Room*"]);
        Assert.Equal("*Surround*, *Room*", merged);
    }

    [Fact]
    public async Task SamplePatternBrowserViewModel_FiltersAndBuildsMultiPatternSelection()
    {
        var entries = new List<PauseSampleEntry>
        {
            new() { RelativePath = @"Samples\Vln_Close_C4.ncw", SizeBytes = 1000, SourceContainer = "Part1.nkx" },
            new() { RelativePath = @"Samples\Vln_Surround_C4.ncw", SizeBytes = 2000, SourceContainer = "Part1.nkx" },
            new() { RelativePath = @"Samples\Vln_Room_C4.ncw", SizeBytes = 3000, SourceContainer = "Part2.nkx" }
        };

        var vm = new SamplePatternBrowserViewModel("Strings", entries, "*Room*");
        await vm.LoadSuggestionsAsync();

        Assert.True(vm.HasMultipleContainers);
        Assert.Equal(3, vm.TotalCount);
        Assert.Equal(1, vm.MatchedCount);
        Assert.Equal(3000, vm.MatchedBytes);

        // Filter to Surround and add it as a pattern
        vm.SearchFilter = "Surround";
        Assert.Single(vm.FilteredRows);
        vm.AddFilterAsPattern();

        Assert.Equal("*Room*, *Surround*", vm.GetConfirmedPatternsString());
        Assert.Equal(2, vm.MatchedCount);
        Assert.Equal(5000, vm.MatchedBytes);

        // Show only matched samples while clearing search filter
        vm.ClearSearchFilter();
        vm.ShowOnlyMatchedSamples = true;
        Assert.Equal(2, vm.FilteredRows.Count);

        // Remove one chip
        vm.RemovePatternChip("*Room*");
        Assert.Equal("*Surround*", vm.GetConfirmedPatternsString());
        Assert.Single(vm.FilteredRows);
    }

    [Fact]
    public void PauseContext_KeepsSampleEntriesSynchronizedOnDelete()
    {
        var entries = new List<PauseSampleEntry>
        {
            new() { RelativePath = @"Samples\Kick_Close.ncw", SizeBytes = 500, SourceContainer = "Drums.nkx" },
            new() { RelativePath = @"Samples\Kick_Surround.ncw", SizeBytes = 900, SourceContainer = "Drums.nkx" }
        };

        var ctx = new PauseContext("Drums", entries, totalFiles: 2);
        Assert.Equal(2, ctx.SampleEntries.Count);

        int removed = ctx.DeleteMatchingFiles(["*Surround*"]);
        Assert.Equal(1, removed);
        Assert.Single(ctx.SampleEntries);
        Assert.Equal(@"Samples\Kick_Close.ncw", ctx.SampleEntries[0].RelativePath);
    }

    [Fact]
    public async Task ConvertLibraryAsync_MergeAll_HonorsPauseDeletedEntries()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_MergePauseTest_{Guid.NewGuid():N}");
        string srcDir = Path.Combine(tempRoot, "SourceLib");
        string dstDir = Path.Combine(tempRoot, "DestLib");
        string packStaging = Path.Combine(tempRoot, "PackStaging");

        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(packStaging, "Samples"));

        byte[] ncwBytes = DummyAssetProvider.GetDummyNcwBytes(2);
        File.WriteAllBytes(Path.Combine(packStaging, "Samples", "Horn_Close.ncw"), ncwBytes);
        File.WriteAllBytes(Path.Combine(packStaging, "Samples", "Horn_Surround.ncw"), ncwBytes);

        await NkxArchiveWriter.PackAsync(new NkxArchiveWriter.PackOptions
        {
            SourcePathOrFileList = packStaging,
            OutputFilePath = Path.Combine(srcDir, "Brass.nkx")
        });

        try
        {
            var service = new LibraryConversionService();
            var options = new LibraryConversionOptions
            {
                SourceDirectory = srcDir,
                DestinationDirectory = dstDir,
                WorkflowMode = ConversionWorkflowMode.Advanced,
                MergeAllMonoliths = true,
                MergeBaseName = "MergedBrass",
                EnableDummyFill = true,
                PauseAfterNkx = true,
                PauseHandler = async ctx =>
                {
                    Assert.Equal(2, ctx.SampleEntries.Count);
                    ctx.DeleteMatchingFiles(["*Surround*"]);
                    await Task.Yield();
                    return PauseResult.Proceed();
                }
            };

            var result = await service.ConvertLibraryAsync(options);

            Assert.True(result.IsSuccess);
            Assert.Equal(1, result.DummiesInserted);
            Assert.Equal(1, result.AudioSamplesConverted);

            string outNkx = Path.Combine(dstDir, "MergedBrass.nkx");
            Assert.True(File.Exists(outNkx));
            using var archive = NkxArchive.Open(outNkx);
            Assert.Equal(2, archive.Entries.Count(e => !e.IsDirectory));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public async Task SampleCatalogSession_LoadsBoundedBatchesByContainerAndSampleLimit()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_SessionBatchTest_{Guid.NewGuid():N}");
        string srcDir = Path.Combine(tempRoot, "SourceLib");
        Directory.CreateDirectory(srcDir);

        byte[] ncwBytes = DummyAssetProvider.GetDummyNcwBytes(2);

        for (int n = 1; n <= 3; n++)
        {
            string packStaging = Path.Combine(tempRoot, $"Pack{n}");
            Directory.CreateDirectory(Path.Combine(packStaging, "Samples"));
            for (int s = 1; s <= 4; s++)
            {
                File.WriteAllBytes(Path.Combine(packStaging, "Samples", $"Vln_{n}_S{s}.ncw"), ncwBytes);
            }

            await NkxArchiveWriter.PackAsync(new NkxArchiveWriter.PackOptions
            {
                SourcePathOrFileList = packStaging,
                OutputFilePath = Path.Combine(srcDir, $"Part{n}.nkx")
            });
        }

        try
        {
            // 1. Container cap: max 2 containers per batch out of 3
            var session = await SampleCatalogService.CreateSessionAsync(srcDir);
            Assert.Equal(3, session.TotalContainers);

            var batch1 = await session.LoadNextBatchAsync(maxContainers: 2, maxSamples: 5000);
            Assert.Equal(8, batch1.Entries.Count);
            Assert.Equal(2, batch1.LoadedContainers);
            Assert.True(batch1.HasMore);
            Assert.DoesNotContain(batch1.Entries, e => e.SourceContainer == "Part3.nkx");

            var batch2 = await session.LoadNextBatchAsync(maxContainers: 2, maxSamples: 5000);
            Assert.Equal(4, batch2.Entries.Count);
            Assert.Equal(3, batch2.LoadedContainers);
            Assert.False(batch2.HasMore);
            Assert.All(batch2.Entries, e => Assert.Equal("Part3.nkx", e.SourceContainer));

            // 2. Sample count cap inside containers: 5 samples per batch out of 12 total
            var sessionSmall = await SampleCatalogService.CreateSessionAsync(srcDir);
            var s1 = await sessionSmall.LoadNextBatchAsync(maxContainers: 2, maxSamples: 5);
            Assert.Equal(5, s1.Entries.Count);
            Assert.True(s1.HasMore);

            var s2 = await sessionSmall.LoadNextBatchAsync(maxContainers: 2, maxSamples: 5);
            Assert.Equal(5, s2.Entries.Count);
            Assert.True(s2.HasMore);

            var s3 = await sessionSmall.LoadNextBatchAsync(maxContainers: 2, maxSamples: 5);
            Assert.Equal(2, s3.Entries.Count);
            Assert.False(s3.HasMore);

            var combinedPaths = s1.Entries.Concat(s2.Entries).Concat(s3.Entries).Select(e => e.RelativePath).ToList();
            Assert.Equal(12, combinedPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public void SuggestPatterns_DetectsGluedCamelCaseAndLowercaseMicVariantsWithoutSeparators()
    {
        // Case 1: CamelCase + trailing note (user example: cello1legatoFARA#.ncw)
        var camelEntries = new List<PauseSampleEntry>
        {
            new() { RelativePath = "cello1legatoFARA#.ncw", SizeBytes = 3000 },
            new() { RelativePath = "cello1legatoFARC4.ncw", SizeBytes = 3000 },
            new() { RelativePath = "cello1staccatoFARA#.ncw", SizeBytes = 3000 },
            new() { RelativePath = "cello1legatoCLOSEA#.ncw", SizeBytes = 2000 },
            new() { RelativePath = "cello1legatoCLOSEC4.ncw", SizeBytes = 2000 },
            new() { RelativePath = "cello1staccatoCLOSEA#.ncw", SizeBytes = 2000 }
        };

        var camelSuggestions = SamplePatternHelper.SuggestPatterns(camelEntries);
        Assert.Contains(camelSuggestions, s => s.Pattern.Equals("*FAR*", StringComparison.OrdinalIgnoreCase) && s.MatchCount == 3);
        Assert.Contains(camelSuggestions, s => s.Pattern.Equals("*CLOSE*", StringComparison.OrdinalIgnoreCase) && s.MatchCount == 3);
        Assert.DoesNotContain(camelSuggestions, s => s.Pattern.Equals("*cello*", StringComparison.OrdinalIgnoreCase));

        // Case 2: All-lowercase glued names with zero separators and zero CamelCase
        var lowerEntries = new List<PauseSampleEntry>
        {
            new() { RelativePath = "cello1legatofara#.ncw", SizeBytes = 3000 },
            new() { RelativePath = "cello1legatofarc4.ncw", SizeBytes = 3000 },
            new() { RelativePath = "cello1legatoclosea#.ncw", SizeBytes = 2000 },
            new() { RelativePath = "cello1legatoclosec4.ncw", SizeBytes = 2000 },
            new() { RelativePath = "cello1staccatofara#.ncw", SizeBytes = 3000 },
            new() { RelativePath = "cello1staccatoclosea#.ncw", SizeBytes = 2000 }
        };

        var lowerSuggestions = SamplePatternHelper.SuggestPatterns(lowerEntries);
        Assert.Contains(lowerSuggestions, s => s.Pattern.Equals("*far*", StringComparison.OrdinalIgnoreCase) && s.MatchCount == 3);
        Assert.Contains(lowerSuggestions, s => s.Pattern.Equals("*close*", StringComparison.OrdinalIgnoreCase) && s.MatchCount == 3);
    }

    [Fact]
    public void SuggestPatterns_DeduplicatesIdenticalSetsAndDropsSubsumingParentTokens()
    {
        var entries = new List<PauseSampleEntry>
        {
            new() { RelativePath = @"Samples\Mic1\Vln_Mic1_C4.ncw", SizeBytes = 1000 },
            new() { RelativePath = @"Samples\Mic1\Vln_Mic1_D4.ncw", SizeBytes = 1000 },
            new() { RelativePath = @"Samples\Mic2\Vln_Mic2_C4.ncw", SizeBytes = 1000 },
            new() { RelativePath = @"Samples\Mic2\Vln_Mic2_D4.ncw", SizeBytes = 1000 },
            new() { RelativePath = @"Samples\Mic3\Vln_Mic3_C4.ncw", SizeBytes = 1000 },
            new() { RelativePath = @"Samples\Mic3\Vln_Mic3_D4.ncw", SizeBytes = 1000 }
        };

        var suggestions = SamplePatternHelper.SuggestPatterns(entries);

        Assert.Contains(suggestions, s => s.Pattern.Equals("*Mic1*", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(suggestions, s => s.Pattern.Equals("*Mic2*", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(suggestions, s => s.Pattern.Equals("*Mic3*", StringComparison.OrdinalIgnoreCase));
        // Broad *Mic* matches 100% and subsumes Mic1/Mic2/Mic3: must not appear
        Assert.DoesNotContain(suggestions, s => s.Pattern.Equals("*Mic*", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SamplePatternBrowserViewModel_LoadMorePreservesSelectedPatterns()
    {
        var allEntries = Enumerable.Range(1, 10)
            .Select(i => new PauseSampleEntry
            {
                RelativePath = i % 2 == 0 ? $@"Samples\Vln_{i}_Surround.ncw" : $@"Samples\Vln_{i}_Close.ncw",
                SizeBytes = 1000,
                SourceContainer = i <= 5 ? "Part1.nkx" : "Part2.nkx"
            })
            .ToList();

        var source = new InMemorySampleCatalogSource(allEntries);
        var batch1 = await source.LoadNextBatchAsync(maxContainers: 2, maxSamples: 5);

        var vm = new SamplePatternBrowserViewModel("Strings", source, batch1, "*Surround*");
        Assert.Equal(5, vm.TotalCount);
        Assert.True(vm.HasMoreSamples);
        Assert.Equal(2, vm.MatchedCount);

        await vm.LoadMoreSamplesAsync();

        Assert.Equal(10, vm.TotalCount);
        Assert.False(vm.HasMoreSamples);
        Assert.Equal("*Surround*", vm.GetConfirmedPatternsString());
        Assert.Equal(5, vm.MatchedCount);
    }
}
