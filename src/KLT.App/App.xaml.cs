namespace KLT.App;

using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Preload native audio processing libraries (FFTW3, libsndfile, ReSampler)
        try
        {
            string baseDir = AppContext.BaseDirectory;
            string[] nativeDlls = ["libfftw3-3.dll", "sndfile.dll", "resampler.dll"];
            foreach (var dll in nativeDlls)
            {
                string p = Path.Combine(baseDir, dll);
                if (File.Exists(p))
                {
                    System.Runtime.InteropServices.NativeLibrary.TryLoad(p, out _);
                }
            }
        }
        catch { }

        CleanAllTemporaryData();

        AppDomain.CurrentDomain.ProcessExit += (s, args) =>
        {
            CleanAllTemporaryData();
        };

        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            LogCrash("AppDomain.UnhandledException", args.ExceptionObject as Exception);
        };

        DispatcherUnhandledException += (s, args) =>
        {
            LogCrash("DispatcherUnhandledException", args.Exception);
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Let a running task observe the cancellation before the queue worker is shut down.
        try { KLT.Application.Tasks.TaskQueue.Default.CancelActiveTask(); } catch { }
        try { KLT.Application.Tasks.TaskQueue.Default.Dispose(); } catch { }

        CleanAllTemporaryData();
        base.OnExit(e);
    }

    private static void CleanAllTemporaryData()
    {
        try
        {
            KLT.Application.Extraction.DragDropStagingService.CleanStaging();
        }
        catch { }

        try
        {
            PurgeExpiredExtractionSpool();
        }
        catch { }

        try
        {
            KLT.Application.Explorer.FileLauncherService.CleanExternalPreviewCache();
        }
        catch { }

        try
        {
            KLT.Application.Audio.AudioPlayerService.CleanPreviewCache();
        }
        catch { }
    }

    /// <summary>
    /// Deletes spool files an interrupted extraction left behind. A file younger than a day may
    /// still belong to another instance, so it is only removed on a later start.
    /// </summary>
    private static void PurgeExpiredExtractionSpool()
    {
        string spoolDirectory = KLT.Application.Extraction.ExtractionService.SpoolDirectory;
        if (!Directory.Exists(spoolDirectory)) return;

        DateTime cutoff = DateTime.UtcNow.AddHours(-24);
        foreach (string file in Directory.EnumerateFiles(spoolDirectory))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
            catch
            {
                // Still held by another instance: leave it for the next run.
            }
        }
    }

    private static void LogCrash(string source, Exception? ex)
    {
        string msg = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex?.ToString()}{Environment.NewLine}";

        // Portable builds keep their logs next to settings.json; an install under Program Files
        // is read-only, so the log falls back to the user profile.
        string portableLog = Path.Combine(AppContext.BaseDirectory, "logs", "crash.log");
        if (!TryAppendLog(portableLog, msg))
        {
            TryAppendLog(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KuLT", "logs", "crash.log"), msg);
        }

        Console.WriteLine(msg);
    }

    private static bool TryAppendLog(string path, string text)
    {
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.AppendAllText(path, text);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
