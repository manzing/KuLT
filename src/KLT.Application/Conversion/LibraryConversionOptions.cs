namespace KLT.Application.Conversion;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;

public sealed class LibraryConversionOptions
{
    public required string SourceDirectory { get; set; }
    public required string DestinationDirectory { get; set; }

    public ConversionWorkflowMode WorkflowMode { get; set; } = ConversionWorkflowMode.Simple;
    public int ReSamplerProfileId { get; set; } = 6;
    public PipelineEngineType PipelineEngine { get; set; } = PipelineEngineType.InRam;

    /// <summary>
    /// When true, creates a subfolder named after the source library in the destination folder.
    /// In UI workflows, this is typically handled by adjusting the destination path directly.
    /// </summary>
    public bool CreateSubfolderInDestination { get; set; } = false;

    /// <summary>
    /// When true, any deleted, stripped, or corrupt audio samples are replaced with silent dummy NCW placeholders.
    /// Default true to prevent Kontakt missing-sample errors.
    /// </summary>
    public bool EnableDummyFill { get; set; } = true;

    /// <summary>
    /// When true, verifies that output paths will not exceed Windows MAX_PATH (260 chars) limit.
    /// </summary>
    public bool CheckPathLengths { get; set; } = true;

    /// <summary>
    /// When true, cleans temporary working and staging directories upon completion.
    /// </summary>
    public bool CleanWorkFiles { get; set; } = true;

    /// <summary>
    /// In Mode 2 (Advanced) or Mode 4 (Strip), pauses execution after unpacking monoliths
    /// to allow the user to review files or strip mic positions/instruments.
    /// </summary>
    public bool PauseAfterNkx { get; set; } = false;

    /// <summary>
    /// In Mode 2 (Advanced), merges all monoliths and loose samples into a single central monolith container.
    /// </summary>
    public bool MergeAllMonoliths { get; set; } = false;

    public string MergeBaseName { get; set; } = "MergedLibrary";

    /// <summary>
    /// Optional comma-separated patterns (e.g. "*Surround*, *Mic3*") used to pre-filter and exclude
    /// audio samples prior to heavy resampling and dithering. Excluded samples bypass audio DSP entirely.
    /// </summary>
    public string? StripPatterns { get; set; }

    /// <summary>
    /// When true, confirmed or pre-configured strip patterns are automatically applied across all subsequent
    /// monolith archives in the conversion run, eliminating repetitive pause prompts on multi-monolith libraries.
    /// </summary>
    public bool ApplyStripToAllNkx { get; set; } = true;

    /// <summary>
    /// Optional asynchronous handler invoked when the conversion reaches the pause step.
    /// </summary>
    public Func<PauseContext, Task<PauseResult>>? PauseHandler { get; set; }
}

public sealed class LibraryConversionResult
{
    public bool IsSuccess { get; set; }
    public TimeSpan Elapsed { get; set; }
    public int MonolithsProcessed { get; set; }
    public int AudioSamplesConverted { get; set; }
    public int AudioSamplesPreserved { get; set; }
    public int DummiesInserted { get; set; }
    public int ExternalFilesCopied { get; set; }

    public long SourceTotalBytes { get; set; }
    public long DestinationTotalBytes { get; set; }

    public double SizeSavingsPercent => SourceTotalBytes > 0 && DestinationTotalBytes > 0 && SourceTotalBytes > DestinationTotalBytes
        ? (1.0 - ((double)DestinationTotalBytes / SourceTotalBytes)) * 100.0
        : 0.0;

    // Converted in parallel: a plain List<T> would corrupt itself when two workers add at once.
    public ConcurrentQueue<string> Warnings { get; } = new();
    public ConcurrentQueue<string> Errors { get; } = new();
}
