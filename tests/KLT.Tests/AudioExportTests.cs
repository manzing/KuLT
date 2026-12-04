namespace KLT.Tests;

using System.IO;
using System.Text;
using KLT.Application.Audio;
using KLT.Application.Extraction;
using NKXTool.Core;
using NKXTool.Core.Containers.Nkx;
using Xunit;

public class AudioExportTests
{
    [Fact]
    public void ConvertAudioFile_RejectsContainerInsteadOfCopyingIt()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"KLT_Export_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);

        try
        {
            string container = Path.Combine(directory, "library.nkx");
            File.WriteAllBytes(container, new byte[4096]);
            string target = Path.Combine(directory, "library.flac");

            var service = new AudioConverterService();
            Assert.Throws<NotSupportedException>(() =>
                service.ConvertAudioFile(container, target, AudioExportFormat.Flac));

            // The regression produced a file the size of the container under a .flac name.
            Assert.False(File.Exists(target));
        }
        finally
        {
            try { Directory.Delete(directory, true); } catch { }
        }
    }

    [Fact]
    public void ConvertAudioFile_StillConvertsWavToFlac()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"KLT_Flac_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);

        try
        {
            string wav = Path.Combine(directory, "tone.wav");
            WriteToneWav(wav);
            string flac = Path.Combine(directory, "tone.flac");

            var service = new AudioConverterService();
            service.ConvertAudioFile(wav, flac, AudioExportFormat.Flac);

            byte[] bytes = File.ReadAllBytes(flac);
            Assert.True(bytes.Length > 4);
            Assert.Equal("fLaC", Encoding.ASCII.GetString(bytes, 0, 4));
        }
        finally
        {
            try { Directory.Delete(directory, true); } catch { }
        }
    }

    [Fact]
    public async Task ExtractArchive_ToFlac_WritesConvertedFlacFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), $"KLT_FlacExtract_{Guid.NewGuid():N}");
        string source = Path.Combine(root, "source");
        Directory.CreateDirectory(Path.Combine(source, "Samples"));
        WriteToneWav(Path.Combine(source, "Samples", "tone.wav"));

        try
        {
            string archivePath = Path.Combine(root, "library.nkx");
            var packResult = await NkxArchiveWriter.PackAsync(new NkxArchiveWriter.PackOptions
            {
                SourcePathOrFileList = source,
                OutputFilePath = archivePath,
                RootDirectoryName = "Samples"
            });
            Assert.True(packResult.IsSuccess, string.Join(" | ", packResult.FailedFiles));

            string destination = Path.Combine(root, "out");
            var service = new ExtractionService();
            await service.ExtractArchiveAsync(archivePath, new ArchiveExtractionOptions
            {
                DestinationFolder = destination,
                ExtractEachArchiveToOwnFolder = false,
                AudioFormat = AudioExportFormat.Flac
            });

            string[] flacs = Directory.GetFiles(destination, "*.flac", SearchOption.AllDirectories);
            Assert.Single(flacs);

            byte[] bytes = File.ReadAllBytes(flacs[0]);
            Assert.True(bytes.Length > 4);
            Assert.Equal("fLaC", Encoding.ASCII.GetString(bytes, 0, 4));

            // A container copy would start with the NKX magic instead of the FLAC signature.
            using var archive = NkxArchive.Open(archivePath);
            Assert.NotEmpty(archive.Entries);
        }
        finally
        {
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
            catch { }
        }
    }

    private static void WriteToneWav(string path, int sampleRate = 44100, double seconds = 0.2)
    {
        const short channels = 1;
        const short bitsPerSample = 16;
        int frames = (int)(sampleRate * seconds);
        short blockAlign = (short)(channels * bitsPerSample / 8);
        int dataSize = frames * blockAlign;

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var writer = new BinaryWriter(stream);

        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataSize);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * blockAlign);
        writer.Write(blockAlign);
        writer.Write(bitsPerSample);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataSize);

        for (int i = 0; i < frames; i++)
        {
            double value = Math.Sin(2 * Math.PI * 440 * i / sampleRate);
            writer.Write((short)(value * short.MaxValue * 0.25));
        }
    }
}
