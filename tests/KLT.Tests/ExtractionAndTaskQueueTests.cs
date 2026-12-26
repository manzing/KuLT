namespace KLT.Tests;

using System.IO;
using System.Text;
using Path = System.IO.Path;
using KLT.Application.Audio;
using KLT.Application.Extraction;
using KLT.Application.Tasks;
using Xunit;

public class ExtractionAndTaskQueueTests
{
    private static readonly string TestSamplesDir =
        Environment.GetEnvironmentVariable("KULT_TEST_SAMPLES") ?? string.Empty;

    [Fact]
    public async Task TaskQueueExecutesStrictlyOneTaskAtATimeSequentially()
    {
        var queue = new TaskQueue();
        int runningCount = 0;
        int maxSimultaneous = 0;
        var completedList = new List<int>();

        var tasks = Enumerable.Range(1, 3).Select(i => new UserTask(
            $"Task {i}",
            "Test",
            "source",
            "dest",
            async (progress, ct) =>
            {
                Interlocked.Increment(ref runningCount);
                int current = runningCount;
                if (current > maxSimultaneous) maxSimultaneous = current;

                await Task.Delay(50, ct);

                lock (completedList)
                {
                    completedList.Add(i);
                }
                Interlocked.Decrement(ref runningCount);
            }
        )).ToList();

        foreach (var t in tasks)
        {
            queue.Enqueue(t);
        }

        // Wait until all 3 completed
        int waited = 0;
        while (completedList.Count < 3 && waited < 2000)
        {
            await Task.Delay(20);
            waited += 20;
        }

        Assert.Equal(3, completedList.Count);
        Assert.Equal(1, maxSimultaneous); // Strictly sequential!
        Assert.Equal(new[] { 1, 2, 3 }, completedList);
    }

    [Fact]
    public async Task TaskQueueSupportsCooperativeCancellation()
    {
        var queue = new TaskQueue();

        var task = new UserTask(
            "Cancellable Task",
            "Test",
            "source",
            "dest",
            async (progress, ct) =>
            {
                await Task.Delay(500, ct);
            }
        );

        queue.Enqueue(task);
        await Task.Delay(30);

        queue.CancelActiveTask();

        int waited = 0;
        while (task.Status == TaskStatus.Running || task.Status == TaskStatus.Cancelling)
        {
            await Task.Delay(20);
            waited += 20;
            if (waited > 1000) break;
        }

        Assert.Equal(TaskStatus.Cancelled, task.Status);
    }

    [Fact]
    public void ExtractionServiceDiscoversArchivesCorrectly()
    {
        if (!Directory.Exists(TestSamplesDir)) return;

        var service = new ExtractionService();
        var direct = service.DiscoverArchives(TestSamplesDir, includeSubfolders: false);

        Assert.NotEmpty(direct);
        Assert.Contains(direct, f => f.EndsWith(".nicnt", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(direct, f => f.EndsWith(".nkr", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(direct, f => f.EndsWith(".nkx", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task FileListExportServiceProducesTextListWithoutExtraction()
    {
        string nicntPath = Path.Combine(TestSamplesDir, "Brass Ensemble.nicnt");
        if (!File.Exists(nicntPath)) return;

        string tempOut = Path.Combine(Path.GetTempPath(), $"KLT_FileList_{Guid.NewGuid()}.txt");
        try
        {
            var exporter = new FileListExportService();
            await exporter.ExportFileListAsync(nicntPath, tempOut);

            Assert.True(File.Exists(tempOut));
            string content = await File.ReadAllTextAsync(tempOut, Encoding.UTF8);

            Assert.Contains("Archive: Brass Ensemble.nicnt", content);
            Assert.Contains("Total entries:", content);
            Assert.Contains("Resources", content);
        }
        finally
        {
            if (File.Exists(tempOut)) File.Delete(tempOut);
        }
    }

    [Fact]
    public async Task ExtractionServiceExtractsArchiveRespectingOwnFolder()
    {
        string nicntPath = Path.Combine(TestSamplesDir, "Brass Ensemble.nicnt");
        if (!File.Exists(nicntPath)) return;

        string tempTarget = Path.Combine(Path.GetTempPath(), $"KLT_Extract_{Guid.NewGuid()}");
        Directory.CreateDirectory(tempTarget);

        try
        {
            var service = new ExtractionService();
            var options = new ArchiveExtractionOptions
            {
                DestinationFolder = tempTarget,
                ExtractEachArchiveToOwnFolder = true,
                CollisionPolicy = CollisionPolicy.Overwrite
            };

            await service.ExtractArchiveAsync(nicntPath, options);

            // Verified folder Brass Ensemble was created inside Destination
            string archiveFolder = Path.Combine(tempTarget, "Brass Ensemble");
            Assert.True(Directory.Exists(archiveFolder));

            var extractedFiles = Directory.GetFiles(archiveFolder, "*.*", SearchOption.AllDirectories);
            Assert.NotEmpty(extractedFiles);
        }
        finally
        {
            if (Directory.Exists(tempTarget)) Directory.Delete(tempTarget, true);
        }
    }

    [Fact]
    public async Task DragDropStagingServiceStagesSelectedEntries()
    {
        string nicntPath = Path.Combine(TestSamplesDir, "Brass Ensemble.nicnt");
        if (!File.Exists(nicntPath)) return;

        string sessionDir = DragDropStagingService.CreateSessionFolder();
        Assert.True(Directory.Exists(sessionDir));

        try
        {
            var relativePaths = new List<string> { "Resources" };
            var staged = await DragDropStagingService.StageInternalEntriesAsync(nicntPath, relativePaths, sessionDir);

            Assert.NotEmpty(staged);
            foreach (var item in staged)
            {
                Assert.True(File.Exists(item) || Directory.Exists(item));
            }
        }
        finally
        {
            DragDropStagingService.SafeDeleteSessionFolder(sessionDir);
            Assert.False(Directory.Exists(sessionDir));
        }
    }

    [Fact]
    public async Task ExtractArchiveAsync_WithWav16Conversion_ExtractsInParallelInRam()
    {
        string nkxPath = Environment.GetEnvironmentVariable("KULT_TEST_NKX") ?? string.Empty;
        if (!File.Exists(nkxPath)) return;

        string tempOut = Path.Combine(Path.GetTempPath(), $"KLT_Wav16_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempOut);

        try
        {
            var service = new ExtractionService();
            var options = new ArchiveExtractionOptions
            {
                DestinationFolder = tempOut,
                AudioFormat = AudioExportFormat.Wav16,
                DitherProfile = 6,
                CollisionPolicy = CollisionPolicy.Overwrite
            };

            var messages = new List<string>();
            var prog = new Progress<TaskProgress>(p =>
            {
                if (p.Message.Contains("Warning")) messages.Add(p.Message);
            });

            var sw = System.Diagnostics.Stopwatch.StartNew();
            await service.ExtractArchiveAsync(nkxPath, options, prog);
            sw.Stop();

            if (messages.Count > 0)
            {
                throw new Exception($"Extraction warnings/errors: {string.Join(" | ", messages.Take(5))}");
            }

            var wavFiles = Directory.GetFiles(tempOut, "*.wav", SearchOption.AllDirectories);
            Assert.NotEmpty(wavFiles);

            // Verify the generated WAV file is valid 16-bit
            var testWav = ConNCW.Core.Wav.WavFile.Open(wavFiles[0]);
            Assert.Equal(16, testWav.Format.BitsPerSample);

            // Log time
            System.Diagnostics.Trace.WriteLine($"Extracted and converted {wavFiles.Length} files to WAV16 in {sw.ElapsedMilliseconds} ms ({sw.Elapsed.TotalSeconds:F2} s)");
        }
        finally
        {
            if (Directory.Exists(tempOut)) Directory.Delete(tempOut, true);
        }
    }

    [Fact]
    public void DragDropStaging_CreationAndExitCleanup_DeletesStagingDirectory()
    {
        string session = DragDropStagingService.CreateSessionFolder();
        Assert.True(Directory.Exists(session));

        string dummyFile = Path.Combine(session, "test.txt");
        File.WriteAllText(dummyFile, "KuLT staging test");
        Assert.True(File.Exists(dummyFile));

        // Call exit cleanup
        DragDropStagingService.CleanStagingOnExit();

        Assert.False(Directory.Exists(session));
    }
}
