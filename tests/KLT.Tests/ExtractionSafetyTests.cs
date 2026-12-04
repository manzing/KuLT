namespace KLT.Tests;

using System.IO;
using KLT.Application.Extraction;
using KLT.Application.Nicnt;
using NKXTool.Core;
using NKXTool.Core.Common;
using NKXTool.Core.Containers.Nkx;
using Xunit;

public class ExtractionSafetyTests
{
    [Fact]
    public async Task ExtractArchive_HonorsCancellation()
    {
        string root = Path.Combine(Path.GetTempPath(), $"KLT_Cancel_{Guid.NewGuid():N}");
        try
        {
            string archivePath = await PackSampleArchiveAsync(root);
            var service = new ExtractionService();
            var options = new ArchiveExtractionOptions
            {
                DestinationFolder = Path.Combine(root, "out"),
                ExtractEachArchiveToOwnFolder = false,
                CollisionPolicy = CollisionPolicy.Overwrite
            };

            using var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => service.ExtractArchiveAsync(archivePath, options, null, cts.Token));

            // A cancelled run must not leave spool files behind for a temporary entry.
            if (Directory.Exists(ExtractionService.SpoolDirectory))
            {
                Assert.Empty(Directory.GetFiles(ExtractionService.SpoolDirectory));
            }
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public async Task ExtractArchive_RenamePolicy_KeepsExistingFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), $"KLT_Rename_{Guid.NewGuid():N}");
        try
        {
            string archivePath = await PackSampleArchiveAsync(root);
            string destination = Path.Combine(root, "out");

            var service = new ExtractionService();
            var options = new ArchiveExtractionOptions
            {
                DestinationFolder = destination,
                ExtractEachArchiveToOwnFolder = false,
                CollisionPolicy = CollisionPolicy.Overwrite
            };

            await service.ExtractArchiveAsync(archivePath, options);

            string[] firstPass = Directory.GetFiles(destination, "*.txt", SearchOption.AllDirectories);
            Assert.NotEmpty(firstPass);

            options.CollisionPolicy = CollisionPolicy.Rename;
            await service.ExtractArchiveAsync(archivePath, options);

            string[] secondPass = Directory.GetFiles(destination, "*.txt", SearchOption.AllDirectories);
            Assert.Equal(firstPass.Length * 2, secondPass.Length);
            Assert.Contains(secondPass, f =>
                Path.GetFileNameWithoutExtension(f).EndsWith("_1", StringComparison.Ordinal));

            // The first extraction is untouched: rename adds a copy, it never replaces.
            foreach (string original in firstPass)
            {
                Assert.False(string.IsNullOrEmpty(await File.ReadAllTextAsync(original)));
            }
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void GenerateAvailableSnpid_ThrowsWhenEveryCodeIsUsed()
    {
        var service = new SnpidCollisionService();

        var error = Record.Exception(() =>
        {
            for (int i = 0; i < 8000; i++)
            {
                service.GenerateAvailableSnpid("U");
            }
        });

        var invalidOperation = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("U", invalidOperation.Message);
    }

    private static async Task<string> PackSampleArchiveAsync(string root)
    {
        string source = Path.Combine(root, "source");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "one.txt"), "alpha");
        await File.WriteAllTextAsync(Path.Combine(source, "two.txt"), "beta");

        string archivePath = Path.Combine(root, "packed.nkx");
        var packResult = await NkxArchiveWriter.PackAsync(new NkxArchiveWriter.PackOptions
        {
            SourcePathOrFileList = source,
            OutputFilePath = archivePath,
            RootDirectoryName = "Samples"
        });

        Assert.True(packResult.IsSuccess, string.Join(" | ", packResult.FailedFiles));
        return archivePath;
    }
}
