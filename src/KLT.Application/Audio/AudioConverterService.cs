namespace KLT.Application.Audio;

using System;
using System.IO;
using NKXTool.Core.Common;
using ConNCW.Core.Engine;
using ConNCW.Core.Logging;
using ConNCW.Core.Models;
using ConNCW.Core.Ncw;
using ConNCW.Core.Resampler;
using ConNCW.Core.Signatures;
using ConNCW.Core.Wav;
using KLT.Application.Tasks;

public sealed class AudioConverterService
{
    private static readonly Lazy<SignatureStore> _signatures = new(() =>
    {
        string baseDir = AppContext.BaseDirectory;
        string[] probes =
        [
            Path.Combine(baseDir, "Signatures", "signatures.json"),
            Path.Combine(baseDir, "signatures.json")
        ];
        foreach (var p in probes)
        {
            if (ExtendedPath.Exists(p)) return new SignatureStore(p);
        }
        return new SignatureStore([]);
    });

    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ncw", ".wav"
    };

    public static bool IsAudioFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path);
        return SupportedExtensions.Contains(ext);
    }

    /// <summary>
    /// Converts a single audio file (.ncw or .wav) to the target export format.
    /// </summary>
    public void ConvertAudioFile(string sourcePath, string destPath, AudioExportFormat targetFormat, int ditherProfile = 6, bool bypassSignature = true)
    {
        if (!ExtendedPath.Exists(sourcePath))
            throw new FileNotFoundException("Source audio file not found", sourcePath);

        string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        string destExt = Path.GetExtension(destPath).ToLowerInvariant();

        string? dir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(dir) && !ExtendedPath.DirectoryExists(dir))
        {
            ExtendedPath.CreateDirectory(dir);
        }

        // 1. If Target is NCW
        if (targetFormat == AudioExportFormat.Ncw)
        {
            if (ext == ".ncw")
            {
                File.Copy(sourcePath, destPath, overwrite: true);
                return;
            }
            if (ext == ".wav")
            {
                var engine = new ConversionEngine(_signatures.Value, new ConversionLogger());
                engine.ConvertFile(sourcePath, destPath, new ConversionOptions
                {
                    Direction = ConversionDirection.WavToNcw,
                    Rewrite = true,
                    BypassSignature = bypassSignature
                });
                return;
            }
        }

        // 2. If Source is NCW and destination is WAV or FLAC
        if (ext == ".ncw")
        {
            var ncw = NcwFile.Open(sourcePath, _signatures.Value, bypassSignature);
            var wav = WavFile.FromNcw(ncw);

            if (targetFormat == AudioExportFormat.Wav16)
            {
                // If already 16-bit PCM or lower, preserve audio bit-depth without resampling
                if (!wav.Format.IsFloat && wav.Format.BitsPerSample <= 16)
                {
                    wav.Save(destPath);
                    return;
                }

                var resampleOptions = new ResampleOptions
                {
                    TargetBits = 16,
                    DitherProfile = ditherProfile,
                    DitherAmount = 1.0,
                    DoublePrecision = true
                };
                byte[] inBytes = wav.ToBytes();
                int effectiveRate = (int)wav.Format.SampleRate;
                byte[] outBytes = NativeReSampler.Resample(inBytes, resampleOptions, effectiveRate);
                wav = WavFile.FromBytes(outBytes);
            }

            if (targetFormat == AudioExportFormat.Flac)
            {
                string tempWav = Path.Combine(Path.GetTempPath(), $"klt_tmp_{Guid.NewGuid():N}.wav");
                try
                {
                    wav.Save(tempWav);
                    NativeSndFile.ConvertWavToFlac(tempWav, destPath);
                }
                finally
                {
                    if (ExtendedPath.Exists(tempWav)) File.Delete(tempWav);
                }
            }
            else
            {
                wav.Save(destPath);
            }
            return;
        }

        // 3. If Source is WAV
        if (ext == ".wav")
        {
            if (targetFormat == AudioExportFormat.Wav24 || targetFormat == AudioExportFormat.Original)
            {
                File.Copy(sourcePath, destPath, overwrite: true);
                return;
            }
            if (targetFormat == AudioExportFormat.Wav16)
            {
                var wav = WavFile.Open(sourcePath);
                if (!wav.Format.IsFloat && wav.Format.BitsPerSample <= 16)
                {
                    if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
                    {
                        File.Copy(sourcePath, destPath, overwrite: true);
                    }
                    return;
                }

                var resampleOptions = new ResampleOptions
                {
                    TargetBits = 16,
                    DitherProfile = ditherProfile,
                    DitherAmount = 1.0,
                    DoublePrecision = true
                };
                byte[] inBytes = wav.ToBytes();
                int effectiveRate = (int)wav.Format.SampleRate;
                byte[] outBytes = NativeReSampler.Resample(inBytes, resampleOptions, effectiveRate);
                var outWav = WavFile.FromBytes(outBytes);
                outWav.Save(destPath);
                return;
            }
            if (targetFormat == AudioExportFormat.Flac)
            {
                NativeSndFile.ConvertWavToFlac(sourcePath, destPath);
                return;
            }
        }

        // A container is not an audio payload. Copying it here produced a file the size of the whole
        // archive under a .wav/.flac name, which is never the conversion the user asked for.
        throw new NotSupportedException(
            $"Unsupported audio source '{Path.GetFileName(sourcePath)}' ({ext}). " +
            "Extract or export the samples stored in the container instead of converting it directly.");
    }

    /// <summary>
    /// Converts raw audio bytes (.ncw or .wav) in memory directly to the destination path.
    /// Pure in-memory processing without intermediate temporary disk files.
    /// </summary>
    public void ConvertAudioBytes(
        byte[] inputBytes,
        string sourceFileName,
        string destinationPath,
        AudioExportFormat targetFormat,
        int ditherProfile = 6,
        bool bypassSignature = true)
    {
        using var ms = new MemoryStream(inputBytes, writable: false);
        ConvertAudioStream(ms, sourceFileName, destinationPath, targetFormat, ditherProfile, bypassSignature);
    }

    /// <summary>
    /// Converts an in-memory stream representing an NCW or WAV sample directly to the destination path.
    /// Pure in-memory processing without intermediate temporary disk files.
    /// </summary>
    public void ConvertAudioStream(
        Stream inputStream,
        string sourceFileName,
        string destinationPath,
        AudioExportFormat targetFormat,
        int ditherProfile = 6,
        bool bypassSignature = true)
    {
        string ext = Path.GetExtension(sourceFileName).ToLowerInvariant();

        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir) && !ExtendedPath.DirectoryExists(dir))
        {
            ExtendedPath.CreateDirectory(dir);
        }

        if (targetFormat == AudioExportFormat.Original || (ext != ".ncw" && ext != ".wav"))
        {
            using var outStream = ExtendedPath.OpenWrite(destinationPath, 64 * 1024);
            inputStream.CopyTo(outStream);
            return;
        }

        // 1. If Target is NCW
        if (targetFormat == AudioExportFormat.Ncw)
        {
            if (ext == ".ncw")
            {
                using var outStream = ExtendedPath.OpenWrite(destinationPath, 64 * 1024);
                inputStream.CopyTo(outStream);
                return;
            }
            if (ext == ".wav")
            {
                var wav = WavFile.Open(inputStream);
                var interleaved = wav.GetInterleavedSamples();
                var ncw = NcwFile.FromPcm(wav.Format, interleaved, "01A89ED631010000");
                ncw.Save(destinationPath);
                return;
            }
        }

        // 2. If Source is NCW and destination is WAV or FLAC
        if (ext == ".ncw")
        {
            NcwFile ncw;
            if (inputStream is MemoryStream ms)
            {
                ncw = NcwFile.Open(ms, _signatures.Value, bypassSignature);
            }
            else
            {
                using var memStream = new MemoryStream();
                inputStream.CopyTo(memStream);
                memStream.Position = 0;
                ncw = NcwFile.Open(memStream, _signatures.Value, bypassSignature);
            }

            var wav = WavFile.FromNcw(ncw);

            if (targetFormat == AudioExportFormat.Wav16)
            {
                // If already 16-bit PCM or lower, preserve audio bit-depth without resampling
                if (!wav.Format.IsFloat && wav.Format.BitsPerSample <= 16)
                {
                    wav.Save(destinationPath);
                    return;
                }

                var resampleOptions = new ResampleOptions
                {
                    TargetBits = 16,
                    DitherProfile = ditherProfile,
                    DitherAmount = 1.0,
                    DoublePrecision = true
                };
                byte[] inBytes = wav.ToBytes();
                int effectiveRate = (int)wav.Format.SampleRate;
                byte[] outBytes = NativeReSampler.Resample(inBytes, resampleOptions, effectiveRate);
                wav = WavFile.FromBytes(outBytes);
            }

            if (targetFormat == AudioExportFormat.Flac)
            {
                string tempWav = Path.Combine(Path.GetTempPath(), $"klt_tmp_{Guid.NewGuid():N}.wav");
                try
                {
                    wav.Save(tempWav);
                    NativeSndFile.ConvertWavToFlac(tempWav, destinationPath);
                }
                finally
                {
                    if (ExtendedPath.Exists(tempWav)) File.Delete(tempWav);
                }
            }
            else
            {
                wav.Save(destinationPath);
            }
            return;
        }

        // 3. If Source is WAV
        if (ext == ".wav")
        {
            var wav = WavFile.Open(inputStream);

            if (targetFormat == AudioExportFormat.Wav24 || targetFormat == AudioExportFormat.Original)
            {
                wav.Save(destinationPath);
                return;
            }

            if (targetFormat == AudioExportFormat.Wav16)
            {
                if (!wav.Format.IsFloat && wav.Format.BitsPerSample <= 16)
                {
                    wav.Save(destinationPath);
                    return;
                }

                var resampleOptions = new ResampleOptions
                {
                    TargetBits = 16,
                    DitherProfile = ditherProfile,
                    DitherAmount = 1.0,
                    DoublePrecision = true
                };
                byte[] inBytes = wav.ToBytes();
                int effectiveRate = (int)wav.Format.SampleRate;
                byte[] outBytes = NativeReSampler.Resample(inBytes, resampleOptions, effectiveRate);
                var outWav = WavFile.FromBytes(outBytes);
                outWav.Save(destinationPath);
                return;
            }

            if (targetFormat == AudioExportFormat.Flac)
            {
                string tempWav = Path.Combine(Path.GetTempPath(), $"klt_tmp_{Guid.NewGuid():N}.wav");
                try
                {
                    wav.Save(tempWav);
                    NativeSndFile.ConvertWavToFlac(tempWav, destinationPath);
                }
                finally
                {
                    if (ExtendedPath.Exists(tempWav)) File.Delete(tempWav);
                }
                return;
            }
        }

        // Fallback direct copy
        using (var outStream = ExtendedPath.OpenWrite(destinationPath, 64 * 1024))
        {
            inputStream.CopyTo(outStream);
        }
    }

    /// <summary>
    /// Converts an explicit list of audio files into a target directory using parallel CPU workers.
    /// </summary>
    public async Task ConvertFilesAsync(
        IReadOnlyList<string> sourceFiles,
        string targetDir,
        AudioExportFormat targetFormat,
        int ditherProfile = 6,
        bool overwrite = true,
        IProgress<TaskProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var files = sourceFiles
            .Where(f => !string.IsNullOrWhiteSpace(f) && ExtendedPath.Exists(f))
            .Select(f => new FileInfo(f))
            .ToList();

        int total = files.Count;
        if (total == 0)
        {
            progress?.Report(new TaskProgress
            {
                ItemsProcessed = 0,
                TotalItems = 0,
                Message = "No supported audio files found."
            });
            return;
        }

        int processed = 0;
        long totalBytes = files.Sum(f => f.Length);
        long processedBytes = 0;

        int threadCount = Math.Max(2, Math.Min(Environment.ProcessorCount, total));
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = threadCount,
            CancellationToken = cancellationToken
        };

        long lastReportTick = 0;
        void ReportProgress(int p, long b, string currentItem, string message, bool force = false)
        {
            if (progress == null) return;
            long now = Environment.TickCount64;
            if (force || p == 1 || p == total || (now - Volatile.Read(ref lastReportTick)) > 60)
            {
                Volatile.Write(ref lastReportTick, now);
                progress.Report(new TaskProgress
                {
                    ItemsProcessed = p,
                    TotalItems = total,
                    BytesProcessed = b,
                    TotalBytes = totalBytes,
                    CurrentItemName = currentItem,
                    Message = message
                });
            }
        }

        await Parallel.ForEachAsync(files, parallelOptions, async (file, ct) =>
        {
            ct.ThrowIfCancellationRequested();

            string targetExt = GetTargetExtension(targetFormat, file.Extension);
            string targetPath = Path.Combine(targetDir, Path.ChangeExtension(file.Name, targetExt));

            if (ExtendedPath.Exists(targetPath) && !overwrite)
            {
                int curP = Interlocked.Increment(ref processed);
                long curB = Interlocked.Add(ref processedBytes, file.Length);
                ReportProgress(curP, curB, file.Name, $"Skipped: {file.Name}", force: (curP == total));
                return;
            }

            try
            {
                ConvertAudioFile(file.FullName, targetPath, targetFormat, ditherProfile);

                int curP = Interlocked.Increment(ref processed);
                long curB = Interlocked.Add(ref processedBytes, file.Length);
                ReportProgress(curP, curB, file.Name, $"Converted: {file.Name} -> {Path.GetFileName(targetPath)}", force: (curP == total));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (total == 1)
                {
                    throw;
                }
                int curP = Interlocked.Increment(ref processed);
                long curB = Interlocked.Add(ref processedBytes, file.Length);
                ReportProgress(curP, curB, file.Name, $"Warning on {file.Name}: {ex.Message}", force: (curP == total));
            }
        });
    }

    /// <summary>
    /// Recursively or flatly converts all audio files from a directory into a target directory using parallel CPU workers.
    /// </summary>
    public async Task ConvertDirectoryAsync(
        string sourceDir,
        string targetDir,
        AudioExportFormat targetFormat,
        int ditherProfile = 6,
        bool recursive = true,
        bool overwrite = true,
        IProgress<TaskProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!ExtendedPath.DirectoryExists(sourceDir))
            throw new DirectoryNotFoundException($"Source directory not found: {sourceDir}");

        var searchOption = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var dirInfo = new DirectoryInfo(sourceDir);
        var files = dirInfo.EnumerateFiles("*.*", searchOption)
                           .Where(f => SupportedExtensions.Contains(f.Extension))
                           .ToList();

        int total = files.Count;
        if (total == 0)
        {
            progress?.Report(new TaskProgress
            {
                ItemsProcessed = 0,
                TotalItems = 0,
                Message = "No supported audio files found."
            });
            return;
        }

        int processed = 0;
        long totalBytes = files.Sum(f => f.Length);
        long processedBytes = 0;

        int threadCount = Math.Max(2, Environment.ProcessorCount);
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = threadCount,
            CancellationToken = cancellationToken
        };

        long lastReportTick = 0;
        void ReportProgress(int p, long b, string currentItem, string message, bool force = false)
        {
            if (progress == null) return;
            long now = Environment.TickCount64;
            if (force || p == 1 || p == total || (now - Volatile.Read(ref lastReportTick)) > 60)
            {
                Volatile.Write(ref lastReportTick, now);
                progress.Report(new TaskProgress
                {
                    ItemsProcessed = p,
                    TotalItems = total,
                    BytesProcessed = b,
                    TotalBytes = totalBytes,
                    CurrentItemName = currentItem,
                    Message = message
                });
            }
        }

        await Parallel.ForEachAsync(files, parallelOptions, async (file, ct) =>
        {
            ct.ThrowIfCancellationRequested();

            string relativePath = Path.GetRelativePath(sourceDir, file.FullName);
            string targetExt = GetTargetExtension(targetFormat, file.Extension);
            string targetRelative = Path.ChangeExtension(relativePath, targetExt);
            string targetPath = Path.Combine(targetDir, targetRelative);

            if (ExtendedPath.Exists(targetPath) && !overwrite)
            {
                int curP = Interlocked.Increment(ref processed);
                long curB = Interlocked.Add(ref processedBytes, file.Length);
                ReportProgress(curP, curB, file.Name, $"Skipped: {file.Name}");
                return;
            }

            try
            {
                ConvertAudioFile(file.FullName, targetPath, targetFormat, ditherProfile);

                int curP = Interlocked.Increment(ref processed);
                long curB = Interlocked.Add(ref processedBytes, file.Length);
                ReportProgress(curP, curB, file.Name, $"Converted: {file.Name} -> {Path.GetFileName(targetPath)}", force: (curP == total));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                int curP = Interlocked.Increment(ref processed);
                long curB = Interlocked.Add(ref processedBytes, file.Length);
                ReportProgress(curP, curB, file.Name, $"Warning on {file.Name}: {ex.Message}", force: (curP == total));
            }
        });
    }

    public static string GetTargetExtension(AudioExportFormat format, string sourceExt)
    {
        return format switch
        {
            AudioExportFormat.Flac => ".flac",
            AudioExportFormat.Wav16 => ".wav",
            AudioExportFormat.Wav24 => ".wav",
            AudioExportFormat.Ncw => ".ncw",
            _ => sourceExt
        };
    }
}
