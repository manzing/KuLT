namespace KLT.Application.Audio;

public enum AudioExportFormat
{
    /// <summary>
    /// Keep exact original container data (.ncw or .wav) without modification.
    /// </summary>
    Original,

    /// <summary>
    /// Decompress to studio-grade WAV (24-bit PCM).
    /// </summary>
    Wav24,

    /// <summary>
    /// Decompress and dither to WAV (16-bit PCM) via high-grade ReSampler.
    /// </summary>
    Wav16,

    /// <summary>
    /// Free Lossless Audio Codec (FLAC) preserving sample rate, bit depth, and channels.
    /// </summary>
    Flac,

    /// <summary>
    /// Native Instruments NCW lossless compression format.
    /// </summary>
    Ncw
}
