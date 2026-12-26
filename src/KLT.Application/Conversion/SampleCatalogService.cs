namespace KLT.Application.Conversion;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NKXTool.Core;

public sealed class SampleCatalogBatch
{
    public required IReadOnlyList<PauseSampleEntry> Entries { get; init; }
    public required int LoadedContainers { get; init; }
    public required int TotalContainers { get; init; }
    public int? TotalKnownSamples { get; init; }
    public required bool HasMore { get; init; }
}

public interface ISampleCatalogSource
{
    int TotalContainers { get; }
    int LoadedContainers { get; }
    int? TotalKnownSamples { get; }
    bool HasMore { get; }

    Task<SampleCatalogBatch> LoadNextBatchAsync(
        int maxContainers = SampleCatalogService.DefaultMaxContainersPerBatch,
        int maxSamples = SampleCatalogService.DefaultMaxSamplesPerBatch,
        CancellationToken cancellationToken = default);

    Task<SampleCatalogBatch> LoadAllAsync(CancellationToken cancellationToken = default);
}

public sealed class InMemorySampleCatalogSource : ISampleCatalogSource
{
    private readonly IReadOnlyList<PauseSampleEntry> _allEntries;
    private readonly int _totalContainers;
    private int _offset;

    public InMemorySampleCatalogSource(IReadOnlyList<PauseSampleEntry> entries)
    {
        _allEntries = entries;
        _totalContainers = Math.Max(1, entries
            .Select(e => e.SourceContainer)
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count());
    }

    public int TotalContainers => _totalContainers;
    public int LoadedContainers => _offset <= 0
        ? 0
        : Math.Max(1, _allEntries
            .Take(_offset)
            .Select(e => e.SourceContainer)
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count());

    public int? TotalKnownSamples => _allEntries.Count;
    public bool HasMore => _offset < _allEntries.Count;

    public Task<SampleCatalogBatch> LoadNextBatchAsync(
        int maxContainers = SampleCatalogService.DefaultMaxContainersPerBatch,
        int maxSamples = SampleCatalogService.DefaultMaxSamplesPerBatch,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        int take = Math.Min(Math.Max(1, maxSamples), Math.Max(0, _allEntries.Count - _offset));
        var slice = take > 0
            ? _allEntries.Skip(_offset).Take(take).ToList()
            : new List<PauseSampleEntry>();
        _offset += take;

        return Task.FromResult(new SampleCatalogBatch
        {
            Entries = slice,
            LoadedContainers = LoadedContainers,
            TotalContainers = TotalContainers,
            TotalKnownSamples = _allEntries.Count,
            HasMore = HasMore
        });
    }

    public Task<SampleCatalogBatch> LoadAllAsync(CancellationToken cancellationToken = default) =>
        LoadNextBatchAsync(int.MaxValue, int.MaxValue, cancellationToken);
}

public sealed class SampleCatalogSession : ISampleCatalogSource
{
    private readonly string _sourceDirectory;
    private readonly List<string> _nkxFiles;
    private readonly List<string> _looseAudioFiles;
    private readonly object _gate = new();

    private int _nkxIndex;
    private int _entryIndexInNkx;
    private int _looseIndex;

    internal SampleCatalogSession(string sourceDirectory, List<string> nkxFiles, List<string> looseAudioFiles)
    {
        _sourceDirectory = sourceDirectory;
        _nkxFiles = nkxFiles;
        _looseAudioFiles = looseAudioFiles;
    }

    public int TotalContainers => _nkxFiles.Count + (_looseAudioFiles.Count > 0 ? 1 : 0);

    public int LoadedContainers
    {
        get
        {
            lock (_gate)
            {
                int count = _nkxIndex + (_entryIndexInNkx > 0 ? 1 : 0);
                if (_looseAudioFiles.Count > 0 && _looseIndex > 0)
                    count++;
                return Math.Min(TotalContainers, count);
            }
        }
    }

    public int? TotalKnownSamples => null;
    public bool HasMore
    {
        get
        {
            lock (_gate)
            {
                return _nkxIndex < _nkxFiles.Count || _looseIndex < _looseAudioFiles.Count;
            }
        }
    }

    public Task<SampleCatalogBatch> LoadNextBatchAsync(
        int maxContainers = SampleCatalogService.DefaultMaxContainersPerBatch,
        int maxSamples = SampleCatalogService.DefaultMaxSamplesPerBatch,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => ReadBatch(maxContainers, maxSamples, cancellationToken), cancellationToken);
    }

    public Task<SampleCatalogBatch> LoadAllAsync(CancellationToken cancellationToken = default) =>
        LoadNextBatchAsync(int.MaxValue, int.MaxValue, cancellationToken);

    private SampleCatalogBatch ReadBatch(int maxContainers, int maxSamples, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var batch = new List<PauseSampleEntry>();
            int containersFinishedInBatch = 0;

            while (_nkxIndex < _nkxFiles.Count &&
                   batch.Count < maxSamples &&
                   containersFinishedInBatch < maxContainers)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string nkxPath = _nkxFiles[_nkxIndex];
                string containerName = Path.GetFileName(nkxPath);
                bool completedThisContainer = true;

                try
                {
                    using var archive = NkxArchive.Open(nkxPath);
                    var entries = archive.Entries;
                    int i = _entryIndexInNkx;

                    for (; i < entries.Count; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var entry = entries[i];
                        if (entry.IsDirectory || !LibraryConversionService.IsAudioEntry(entry.RelativePath))
                            continue;

                        batch.Add(new PauseSampleEntry
                        {
                            RelativePath = entry.RelativePath,
                            SizeBytes = entry.Size,
                            SourceContainer = containerName
                        });

                        if (batch.Count >= maxSamples)
                        {
                            int nextIndex = i + 1;
                            // Advance past any trailing non-audio entries so HasMore isn't falsely true
                            while (nextIndex < entries.Count &&
                                   (entries[nextIndex].IsDirectory || !LibraryConversionService.IsAudioEntry(entries[nextIndex].RelativePath)))
                            {
                                nextIndex++;
                            }
                            _entryIndexInNkx = nextIndex;
                            completedThisContainer = _entryIndexInNkx >= entries.Count;
                            break;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    completedThisContainer = true;
                }

                if (completedThisContainer)
                {
                    _nkxIndex++;
                    _entryIndexInNkx = 0;
                    containersFinishedInBatch++;
                }
            }

            if (_nkxIndex >= _nkxFiles.Count && _looseIndex < _looseAudioFiles.Count && batch.Count < maxSamples)
            {
                while (_looseIndex < _looseAudioFiles.Count && batch.Count < maxSamples)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string loose = _looseAudioFiles[_looseIndex++];
                    long length = 0;
                    try { length = new FileInfo(loose).Length; } catch { }

                    batch.Add(new PauseSampleEntry
                    {
                        RelativePath = Path.GetRelativePath(_sourceDirectory, loose),
                        SizeBytes = length,
                        SourceContainer = "Loose"
                    });
                }
            }

            return new SampleCatalogBatch
            {
                Entries = batch,
                LoadedContainers = LoadedContainers,
                TotalContainers = TotalContainers,
                TotalKnownSamples = null,
                HasMore = HasMore
            };
        }
    }
}

public static class SampleCatalogService
{
    public const int DefaultMaxContainersPerBatch = 2;
    public const int DefaultMaxSamplesPerBatch = 5000;

    /// <summary>
    /// Creates an incremental in-memory catalog session over a Kontakt library folder without
    /// opening every archive upfront.
    /// </summary>
    public static Task<SampleCatalogSession> CreateSessionAsync(
        string sourceDirectory,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(sourceDirectory) || !Directory.Exists(sourceDirectory))
            {
                return new SampleCatalogSession(string.Empty, [], []);
            }

            string srcDir = Path.GetFullPath(sourceDirectory);
            var nkxFiles = new List<string>();
            var looseAudioFiles = new List<string>();

            foreach (var file in Directory.EnumerateFiles(srcDir, "*.*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (file.EndsWith(".nkx", StringComparison.OrdinalIgnoreCase) ||
                    file.EndsWith(".nks", StringComparison.OrdinalIgnoreCase))
                {
                    nkxFiles.Add(file);
                }
                else if (LibraryConversionService.IsAudioEntry(file))
                {
                    looseAudioFiles.Add(file);
                }
            }

            nkxFiles.Sort(StringComparer.OrdinalIgnoreCase);
            looseAudioFiles.Sort(StringComparer.OrdinalIgnoreCase);

            return new SampleCatalogSession(srcDir, nkxFiles, looseAudioFiles);
        }, cancellationToken);
    }

    /// <summary>
    /// Lists all audio sample entries inside a Kontakt library folder using NKXTool.Core's
    /// in-memory archive reader, without extracting anything to disk.
    /// </summary>
    public static async Task<IReadOnlyList<PauseSampleEntry>> ListAudioSamplesAsync(
        string sourceDirectory,
        CancellationToken cancellationToken = default)
    {
        var session = await CreateSessionAsync(sourceDirectory, cancellationToken);
        var batch = await session.LoadAllAsync(cancellationToken);
        return batch.Entries;
    }
}
