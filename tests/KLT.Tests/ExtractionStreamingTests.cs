namespace KLT.Tests;

using System.IO;
using KLT.Application.Extraction;
using NKXTool.Core;
using NKXTool.Core.Common;
using NKXTool.Core.Containers.Nkx;
using Xunit;

public class ExtractionStreamingTests
{
    [Fact]
    public async Task ExtractArchive_ExtractsEveryEntry_ThenHonorsSkipPolicy()
    {
        string root = Path.Combine(Path.GetTempPath(), $"KLT_Stream_{Guid.NewGuid():N}");
        string source = Path.Combine(root, "source");
        Directory.CreateDirectory(Path.Combine(source, "Samples", "Sub"));
        await File.WriteAllTextAsync(Path.Combine(source, "Samples", "Sub", "one.txt"), "alpha");
        await File.WriteAllTextAsync(Path.Combine(source, "two.txt"), "beta");

        try
        {
            string archivePath = Path.Combine(root, "packed.nkx");
            var packResult = await NkxArchiveWriter.PackAsync(new NkxArchiveWriter.PackOptions
            {
                SourcePathOrFileList = source,
                OutputFilePath = archivePath,
                RootDirectoryName = "Samples"
            });

            Assert.True(packResult.IsSuccess, string.Join(" | ", packResult.FailedFiles));
            Assert.True(File.Exists(archivePath));

            string destination = Path.Combine(root, "out");
            var service = new ExtractionService();
            var options = new ArchiveExtractionOptions
            {
                DestinationFolder = destination,
                ExtractEachArchiveToOwnFolder = false,
                CollisionPolicy = CollisionPolicy.Overwrite
            };

            await service.ExtractArchiveAsync(archivePath, options);

            var entries = new List<ArchiveEntry>();
            using (var archive = NkxArchive.Open(archivePath))
            {
                entries.AddRange(archive.Entries.Where(e => !e.IsDirectory));
            }

            Assert.NotEmpty(entries);
            foreach (var entry in entries)
            {
                string expected = Path.Combine(
                    destination,
                    ArchivePathCodec.Encode(entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                Assert.True(File.Exists(expected), $"Missing extracted file: {expected}");
            }

            // Skip policy must leave an existing file untouched.
            string firstFile = Directory
                .GetFiles(destination, "*.txt", SearchOption.AllDirectories)
                .OrderBy(f => f, StringComparer.Ordinal)
                .First();
            await File.WriteAllTextAsync(firstFile, "sentinel");

            options.CollisionPolicy = CollisionPolicy.Skip;
            await service.ExtractArchiveAsync(archivePath, options);

            Assert.Equal("sentinel", await File.ReadAllTextAsync(firstFile));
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
}
