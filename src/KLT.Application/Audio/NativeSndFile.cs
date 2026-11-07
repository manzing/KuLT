namespace KLT.Application.Audio;

using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

/// <summary>
/// Native P/Invoke bindings for sndfile.dll (libsndfile) providing lossless FLAC encoding and decoding.
/// </summary>
public static class NativeSndFile
{
    private const string DllName = "sndfile.dll";

    // Major formats
    public const int SF_FORMAT_WAV  = 0x00010000;
    public const int SF_FORMAT_FLAC = 0x00170000;

    // Subtypes
    public const int SF_FORMAT_PCM_S8 = 0x00000001;
    public const int SF_FORMAT_PCM_16 = 0x00000002;
    public const int SF_FORMAT_PCM_24 = 0x00000003;
    public const int SF_FORMAT_PCM_32 = 0x00000004;
    public const int SF_FORMAT_FLOAT  = 0x00000006;

    // Open modes
    public const int SFM_READ  = 0x10;
    public const int SFM_WRITE = 0x20;

    [StructLayout(LayoutKind.Sequential)]
    public struct SF_INFO
    {
        public long Frames;
        public int SampleRate;
        public int Channels;
        public int Format;
        public int Sections;
        public int Seekable;
    }

    static NativeSndFile()
    {
        NativeLibrary.SetDllImportResolver(typeof(NativeSndFile).Assembly, ResolveDll);
    }

    private static IntPtr ResolveDll(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName is "sndfile" or DllName)
        {
            string baseDir = AppContext.BaseDirectory;
            string[] probePaths =
            [
                Path.Combine(baseDir, DllName),
                Path.Combine(baseDir, "lib", "win-x64", DllName),
                @"D:\Docs\GitHub\conNCW-NG\lib\win-x64\" + DllName
            ];

            foreach (var probe in probePaths)
            {
                if (File.Exists(probe) && NativeLibrary.TryLoad(probe, out var handle))
                {
                    return handle;
                }
            }
        }
        return IntPtr.Zero;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sf_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode, ref SF_INFO sfinfo);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sf_close(IntPtr sndfile);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long sf_readf_int(IntPtr sndfile, [Out] int[] ptr, long frames);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long sf_writef_int(IntPtr sndfile, [In] int[] ptr, long frames);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sf_format_check(ref SF_INFO sfinfo);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sf_strerror(IntPtr sndfile);

    public static string GetLastError(IntPtr sndfile)
    {
        var ptr = sf_strerror(sndfile);
        return ptr != IntPtr.Zero ? Marshal.PtrToStringAnsi(ptr) ?? "Unknown libsndfile error" : "No error";
    }

    /// <summary>
    /// Losslessly converts a WAV file to a FLAC file preserving sample rate, bit depth (16 or 24 bit), and channel count.
    /// </summary>
    public static void ConvertWavToFlac(string sourceWavPath, string destinationFlacPath)
    {
        if (!File.Exists(sourceWavPath))
            throw new FileNotFoundException("Source WAV file not found", sourceWavPath);

        string? destDir = Path.GetDirectoryName(destinationFlacPath);
        if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
        {
            Directory.CreateDirectory(destDir);
        }

        var inInfo = new SF_INFO();
        IntPtr sndIn = sf_open(sourceWavPath, SFM_READ, ref inInfo);
        if (sndIn == IntPtr.Zero)
        {
            throw new InvalidOperationException($"Failed to open source WAV: {GetLastError(IntPtr.Zero)}");
        }

        try
        {
            // Determine bit-depth subtype
            int subFormat = (inInfo.Format & 0x0000FFFF);
            int flacSubFormat = subFormat switch
            {
                SF_FORMAT_PCM_24 => SF_FORMAT_PCM_24,
                _ => SF_FORMAT_PCM_16
            };

            var outInfo = new SF_INFO
            {
                Frames = inInfo.Frames,
                SampleRate = inInfo.SampleRate,
                Channels = inInfo.Channels,
                Format = SF_FORMAT_FLAC | flacSubFormat,
                Sections = 0,
                Seekable = 0
            };

            if (sf_format_check(ref outInfo) == 0)
            {
                throw new InvalidOperationException($"Invalid FLAC format configuration for {inInfo.SampleRate}Hz {inInfo.Channels}ch");
            }

            IntPtr sndOut = sf_open(destinationFlacPath, SFM_WRITE, ref outInfo);
            if (sndOut == IntPtr.Zero)
            {
                throw new InvalidOperationException($"Failed to create FLAC output file: {GetLastError(IntPtr.Zero)}");
            }

            try
            {
                const int bufferFrames = 4096;
                int[] buffer = new int[bufferFrames * inInfo.Channels];

                while (true)
                {
                    long framesRead = sf_readf_int(sndIn, buffer, bufferFrames);
                    if (framesRead <= 0) break;
                    sf_writef_int(sndOut, buffer, framesRead);
                }
            }
            finally
            {
                sf_close(sndOut);
            }
        }
        finally
        {
            sf_close(sndIn);
        }
    }
}
