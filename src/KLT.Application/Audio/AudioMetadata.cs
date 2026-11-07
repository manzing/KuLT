namespace KLT.Application.Audio;

public sealed record AudioMetadata
{
    public string Format { get; init; } = string.Empty;
    public int Channels { get; init; }
    public uint SampleRate { get; init; }
    public int BitsPerSample { get; init; }
    public ulong TotalSamples { get; init; }
    public TimeSpan Duration { get; init; }
    public string? SignatureLabel { get; init; }
    public string? RawSignatureHex { get; init; }

    public string FormattedChannels => Channels switch
    {
        1 => "Mono (1 ch)",
        2 => "Stereo (2 ch)",
        6 => "5.1 Surround (6 ch)",
        _ => $"{Channels} channels"
    };

    public string FormattedSampleRate => SampleRate >= 1000
        ? $"{(SampleRate / 1000.0):0.#} kHz"
        : $"{SampleRate} Hz";

    public string FormattedDuration => Duration.TotalHours >= 1
        ? Duration.ToString(@"hh\:mm\:ss\.fff")
        : Duration.ToString(@"mm\:ss\.fff");

    public string FormattedSummary => $"{FormattedSampleRate} • {BitsPerSample}-bit • {FormattedChannels}";

    public bool IsBypassEligible(int targetBits = 16, int targetRate = 0)
    {
        bool bitsOk = BitsPerSample <= targetBits;
        bool rateOk = targetRate <= 0 || SampleRate == (uint)targetRate;
        return bitsOk && rateOk;
    }
}
