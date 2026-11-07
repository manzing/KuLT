namespace KLT.Application.Conversion;

using System;
using System.IO;

/// <summary>
/// Provides authentic silent NCW and WAV dummy placeholder assets.
/// Fallbacks to embedded base64 assets if on-disk template files are not found.
/// </summary>
public static class DummyAssetProvider
{
    // Authentic silent dummy mono NCW (420 bytes)
    private const string DummyMonoNcwBase64 =
        "Aaie1jEBAAABABAARKwAAAAEAAB4AAAAhAAAACABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAJAAAAAgAQAAFgyaPgAAAAACAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAFgyaPgAAAAACAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    // Authentic silent dummy stereo NCW (708 bytes)
    private const string DummyStereoNcwBase64 =
        "Aaie1jEBAAACABAARKwAAAAEAAB4AAAAhAAAAEACAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACABAABAAgAAFgyaPgAAAAACAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAFgyaPgAAAAACAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAFgyaPgAAAAACAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAFgyaPgAAAAACAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private static readonly Lazy<byte[]> _monoNcwBytes = new(() => LoadOrFallback("dummy_mono.ncw", DummyMonoNcwBase64));
    private static readonly Lazy<byte[]> _stereoNcwBytes = new(() => LoadOrFallback("dummy_stereo.ncw", DummyStereoNcwBase64));

    public static byte[] GetDummyNcwBytes(int channels)
    {
        return channels <= 1 ? _monoNcwBytes.Value : _stereoNcwBytes.Value;
    }

    public static void WriteDummyNcw(string destinationPath, int channels)
    {
        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        byte[] bytes = GetDummyNcwBytes(channels);
        File.WriteAllBytes(destinationPath, bytes);
    }

    private static byte[] LoadOrFallback(string fileName, string embeddedBase64)
    {
        string baseDir = AppContext.BaseDirectory;
        string[] probes =
        [
            Path.Combine(baseDir, "dummy", fileName),
            Path.Combine(baseDir, fileName),
            Path.Combine(@"C:\Dev\AI-Workspaces\Lite_Converter-YDL_4.0-dev\tools\dummy", fileName)
        ];

        foreach (var p in probes)
        {
            if (File.Exists(p))
            {
                try
                {
                    return File.ReadAllBytes(p);
                }
                catch { }
            }
        }

        return Convert.FromBase64String(embeddedBase64);
    }
}
