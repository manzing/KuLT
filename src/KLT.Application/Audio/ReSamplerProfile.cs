namespace KLT.Application.Audio;

using System.Collections.Generic;

/// <summary>
/// Represents one of the 16 noise-shaping dither profiles available in resampler.dll / ReSampler.exe.
/// </summary>
public sealed class ReSamplerProfile
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsRecommended { get; init; }
    public bool IsDefault { get; init; }

    public string BadgeText => IsDefault
        ? "DEFAULT / RECOMMENDED"
        : IsRecommended
            ? "RECOMMENDED"
            : string.Empty;

    public string DisplayTitle => IsDefault
        ? $"Profile {Id} : {Name} (Default / Recommended)"
        : IsRecommended
            ? $"Profile {Id} : {Name} (Recommended)"
            : $"Profile {Id} : {Name}";

    public string FullDescription => $"{DisplayTitle} — {Description}";

    public override string ToString() => DisplayTitle;

    /// <summary>
    /// Exhaustive list of all 16 ReSampler dither profiles (IDs 0 to 15).
    /// </summary>
    public static IReadOnlyList<ReSamplerProfile> AllProfiles { get; } = new List<ReSamplerProfile>
    {
        new()
        {
            Id = 0,
            Name = "flat tpdf",
            Description = "Triangular PDF flat spectrum. Standard non-shaped dither without frequency weighting.",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 1,
            Name = "classic",
            Description = "Classic high-pass TPDF. Minimal low-frequency noise modulation (High Recommended).",
            IsRecommended = true,
            IsDefault = false
        },
        new()
        {
            Id = 2,
            Name = "flat tpdf (with error-correction feedback)",
            Description = "Flat TPDF with error-correction feedback loop.",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 3,
            Name = "Modified E-Weighted",
            Description = "Psychoacoustic modified E-weighting curve.",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 4,
            Name = "Wannamaker 3-tap",
            Description = "Wannamaker 3-tap light noise shaping (low CPU latency / light curve).",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 5,
            Name = "Lipshitz",
            Description = "Lipshitz optimal psychoacoustic curve optimized for 44.1 kHz.",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 6,
            Name = "standard",
            Description = "Standard Lipshitz F-weighted curve. Optimal dynamic range and auditory masking for Kontakt acoustic samples.",
            IsRecommended = true,
            IsDefault = true
        },
        new()
        {
            Id = 7,
            Name = "Wannamaker 24-tap",
            Description = "Wannamaker 24-tap deep noise shaping for aggressive high-band rejection.",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 8,
            Name = "Wannamaker 9-tap",
            Description = "Wannamaker 9-tap intermediate noise shaping curve.",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 9,
            Name = "High28",
            Description = "High28 28th-order aggressive high-frequency curve shifting noise energy above 18 kHz.",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 10,
            Name = "Improved E-Weighted",
            Description = "Improved E-Weighted. Excellent psychoacoustic balance and inaudible residual noise floor.",
            IsRecommended = true,
            IsDefault = false
        },
        new()
        {
            Id = 11,
            Name = "High30",
            Description = "High30 steep high-frequency 30th-order noise shaping curve.",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 12,
            Name = "High32",
            Description = "High32 ultra-steep 32nd-order curve pushing noise to the Nyquist limit.",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 13,
            Name = "blue noise",
            Description = "Blue noise spectral distribution concentrated in inaudible extreme high frequencies.",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 14,
            Name = "flat rpdf",
            Description = "Flat rectangular PDF noise (standard 1 LSB simple dither).",
            IsRecommended = false,
            IsDefault = false
        },
        new()
        {
            Id = 15,
            Name = "flat rpdf (with error-correction feedback)",
            Description = "Rectangular PDF with error-correction feedback loop.",
            IsRecommended = false,
            IsDefault = false
        }
    };
}
