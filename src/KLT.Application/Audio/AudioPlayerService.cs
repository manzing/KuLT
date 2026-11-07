namespace KLT.Application.Audio;

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ConNCW.Core.Ncw;
using ConNCW.Core.Signatures;
using ConNCW.Core.Wav;
using KLT.Application.Explorer;

public sealed class AudioPlayerService
{
    private static readonly Lazy<SignatureStore> _signatures = new(() =>
    {
        string baseDir = AppContext.BaseDirectory;
        string[] probes =
        [
            Path.Combine(baseDir, "Signatures", "signatures.json"),
            Path.Combine(baseDir, "signatures.json"),
            @"D:\Docs\GitHub\conNCW-NG\src\ConNCW.Core\Signatures\signatures.json"
        ];
        foreach (var p in probes)
        {
            if (File.Exists(p)) return new SignatureStore(p);
        }
        return new SignatureStore([]);
    });

    private static readonly string CacheDirectory = Path.Combine(Path.GetTempPath(), "KuLT_AudioPreview");
    private static readonly string LegacyCacheDirectory = Path.Combine(Path.GetTempPath(), "KLT_AudioPreview");
    private readonly string _cacheDirectory;
    private int _fileToggleIndex;

    public static void CleanPreviewCache()
    {
        DeleteDirectorySafe(CacheDirectory);
        DeleteDirectorySafe(LegacyCacheDirectory);
    }

    private static void DeleteDirectorySafe(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch { }
    }

    public AudioPlayerService()
    {
        _cacheDirectory = CacheDirectory;
        try
        {
            if (!Directory.Exists(_cacheDirectory))
            {
                Directory.CreateDirectory(_cacheDirectory);
            }
        }
        catch { }
    }

    /// <summary>
    /// Checks if the file extension is an audio format supported by KLT native playback.
    /// Supports .ncw, .wav, .flac, .mp3, .aif, .aiff, .ogg, .m4a.
    /// </summary>
    public static bool IsSupportedAudioFormat(string fileNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrPath)) return false;
        string ext = Path.GetExtension(fileNameOrPath).ToLowerInvariant();
        return ext is ".ncw" or ".wav" or ".flac" or ".mp3" or ".aif" or ".aiff" or ".ogg" or ".m4a";
    }

    /// <summary>
    /// Prepares an audio file for playback and returns the local file path that MediaPlayer can play.
    /// Handles physical disk files, in-archive virtual entries, and decompresses .ncw files on the fly.
    /// </summary>
    public async Task<string> PrepareAudioForPlaybackAsync(ExplorerItem item, ExplorerService explorerService, CancellationToken ct = default)
    {
        string ext = Path.GetExtension(item.Name).ToLowerInvariant();

        // 1. If it's a physical disk file and NOT a .ncw file, it can be played directly from its disk path!
        if (!item.IsVirtual && File.Exists(item.FullPath) && ext != ".ncw")
        {
            return item.FullPath;
        }

        // Ensure cache directory exists
        if (!Directory.Exists(_cacheDirectory))
        {
            Directory.CreateDirectory(_cacheDirectory);
        }

        // Alternate slot to prevent file lock collisions between tracks
        int slot = Interlocked.Increment(ref _fileToggleIndex) % 4;

        // 2. If it's a .ncw file (either physical on disk or virtual in an archive)
        if (ext == ".ncw")
        {
            string targetWavPath = Path.Combine(_cacheDirectory, $"preview_{slot}.wav");

            await Task.Run(() =>
            {
                if (item.IsVirtual && item.ArchiveEntry != null && explorerService.CurrentArchive != null)
                {
                    using var stream = explorerService.CurrentArchive.OpenEntryStream(item.ArchiveEntry);
                    using var ms = new MemoryStream();
                    stream.CopyTo(ms);
                    ms.Position = 0;

                    var ncw = NcwFile.Open(ms, _signatures.Value, bypassSignature: true);
                    var wav = WavFile.FromNcw(ncw);
                    wav.Save(targetWavPath);
                }
                else if (File.Exists(item.FullPath))
                {
                    var ncw = NcwFile.Open(item.FullPath, _signatures.Value, bypassSignature: true);
                    var wav = WavFile.FromNcw(ncw);
                    wav.Save(targetWavPath);
                }
                else
                {
                    throw new FileNotFoundException("NCW file could not be found or opened", item.FullPath);
                }
            }, ct);

            return targetWavPath;
        }

        // 3. If it's a virtual file in an archive (e.g. .wav, .flac, .mp3, etc.)
        if (item.IsVirtual && item.ArchiveEntry != null && explorerService.CurrentArchive != null)
        {
            string targetPath = Path.Combine(_cacheDirectory, $"preview_{slot}{ext}");

            await Task.Run(() =>
            {
                using var stream = explorerService.CurrentArchive.OpenEntryStream(item.ArchiveEntry);
                using var outFs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);
                stream.CopyTo(outFs);
            }, ct);

            return targetPath;
        }

        // Fallback: return full path
        return item.FullPath;
    }
}
