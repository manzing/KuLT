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
            KLT.Application.Explorer.FileLauncherService.CleanExternalPreviewCache();
        }
        catch { }

        try
        {
            KLT.Application.Audio.AudioPlayerService.CleanPreviewCache();
        }
        catch { }
    }

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log");
            string msg = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex?.ToString()}{Environment.NewLine}";
            File.AppendAllText(logPath, msg);
            Console.WriteLine(msg);
        }
        catch { }
    }
}
