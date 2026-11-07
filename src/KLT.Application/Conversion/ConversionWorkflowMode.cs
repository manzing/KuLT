namespace KLT.Application.Conversion;

/// <summary>
/// Workflow mode representing the 4 conversion pipelines of LiTE Converter v4.
/// </summary>
public enum ConversionWorkflowMode
{
    /// <summary>
    /// Mode 1: Strict 1:1 structural copy (24-bit -> 16-bit dithered).
    /// </summary>
    Simple,

    /// <summary>
    /// Mode 2: Advanced mode with optional monolith merging, interactive pause for manual edits, and dummy fill.
    /// </summary>
    Advanced,

    /// <summary>
    /// Mode 3: Sequential multi-library queue processing.
    /// </summary>
    Batch,

    /// <summary>
    /// Mode 4: Strip material & insert silent NCW dummies (no 24->16 bit dither, native bit depth preserved).
    /// </summary>
    Strip
}
