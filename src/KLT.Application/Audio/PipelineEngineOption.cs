namespace KLT.Application.Audio;

using System.Collections.Generic;

/// <summary>
/// Execution pipeline options for audio decompression, resampling/dithering, and re-compression.
/// </summary>
public sealed class PipelineEngineOption
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsRecommended { get; init; }
    public bool IsTroubleshootingOnly { get; init; }

    public string BadgeText => IsRecommended
        ? "RECOMMENDED"
        : IsTroubleshootingOnly
            ? "TROUBLESHOOTING ONLY"
            : string.Empty;

    public string DisplayTitle => IsRecommended
        ? $"{Name} — Recommended"
        : IsTroubleshootingOnly
            ? $"{Name} — Troubleshooting only"
            : Name;

    public string FullDescription => $"{DisplayTitle} : {Description}";

    public override string ToString() => DisplayTitle;

    public static IReadOnlyList<PipelineEngineOption> AllEngines { get; } = new List<PipelineEngineOption>
    {
        new()
        {
            Id = "InRAM",
            Name = "In-RAM Native Pipeline (conNCW-NG + resampler.dll)",
            Description = "Recommended — Ultra-fast 100% in-memory audio processing, zero SSD/NVMe wear, native multi-threaded parallelism.",
            IsRecommended = true,
            IsTroubleshootingOnly = false
        },
        new()
        {
            Id = "DiskStaging",
            Name = "File-by-File Disk Staging (Step-by-step drive mode)",
            Description = "Troubleshooting only — Strongly discouraged: significantly slower and causes heavy SSD/NVMe write wear (temporary WAV files on disk).",
            IsRecommended = false,
            IsTroubleshootingOnly = true
        }
    };
}
