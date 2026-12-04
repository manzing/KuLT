namespace KLT.App.Themes;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using KLT.App.ViewModels;

public sealed class AppSettings
{
    /// <summary>Format of the settings file; bumped only when an older file needs converting.</summary>
    public int SettingsSchemaVersion { get; set; } = AppSettingsJson.CurrentSchemaVersion;

    public string AccentColorName { get; set; } = "Kontakt Orange";
    public AppMode StartupMode { get; set; } = AppMode.Browser;
    public string Language { get; set; } = "en-US";
    public List<string>? QuickAccessPaths { get; set; } = null;
    public List<string>? RecentFolders { get; set; } = null;

    // Default & remembered directories
    public string DefaultSourceFolder { get; set; } = string.Empty;
    public string DefaultDestinationFolder { get; set; } = string.Empty;
    public bool RememberLastFolders { get; set; } = true;
    public string LastBrowserFolder { get; set; } = string.Empty;

    // Conversion & audio defaults
    public int DefaultDitherProfileId { get; set; } = 6;
    public string DefaultPipelineEngine { get; set; } = "InRAM";
    public bool DefaultCreateSubfolder { get; set; } = true;
    public bool DefaultCleanWorkFiles { get; set; } = true;
}

public static class ThemeManager
{
    /// <summary>Single %APPDATA% folder used for settings, on read and on write.</summary>
    private const string AppDataFolderName = "KuLT";

    // Attenuated, matte studio colors (less flashy, professional NI studio aesthetic)
    public static readonly Dictionary<string, (Color Accent, Color Hover, Color Subtle)> AccentPalettes = new()
    {
        { "Kontakt Orange", (Color.FromRgb(0xC8, 0x4E, 0x0B), Color.FromRgb(0xD9, 0x5B, 0x16), Color.FromRgb(0x24, 0x15, 0x0D)) },
        { "Cyber Sky", (Color.FromRgb(0x02, 0x78, 0x96), Color.FromRgb(0x0A, 0x8C, 0xAE), Color.FromRgb(0x0F, 0x1E, 0x24)) },
        { "Acid Green", (Color.FromRgb(0x0D, 0x85, 0x5E), Color.FromRgb(0x12, 0x9E, 0x70), Color.FromRgb(0x0E, 0x21, 0x1A)) },
        { "Electric Violet", (Color.FromRgb(0x6B, 0x45, 0xB3), Color.FromRgb(0x7D, 0x55, 0xCB), Color.FromRgb(0x1C, 0x13, 0x2B)) },
        { "Crimson Red", (Color.FromRgb(0xAF, 0x35, 0x35), Color.FromRgb(0xC3, 0x42, 0x42), Color.FromRgb(0x26, 0x12, 0x12)) }
    };

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string CustomSettingsFilePath { get; set; } = string.Empty;

    public static bool IsPortableMode { get; private set; }

    public static string SettingsFile
    {
        get
        {
            if (!string.IsNullOrEmpty(CustomSettingsFilePath))
            {
                return CustomSettingsFilePath;
            }

            // 1. Check if settings.json already exists next to KLT executable (portable mode)
            string localFile = Path.Combine(AppContext.BaseDirectory, "settings.json");
            if (File.Exists(localFile))
            {
                IsPortableMode = true;
                return localFile;
            }

            // 2. If not, test if the application directory is writable (portable first)
            try
            {
                string testWriteFile = Path.Combine(AppContext.BaseDirectory, ".write_test");
                File.WriteAllText(testWriteFile, "test");
                File.Delete(testWriteFile);

                IsPortableMode = true;
                return localFile;
            }
            catch
            {
                // 3. Fallback to AppData (e.g. Program Files installation without write rights)
                IsPortableMode = false;
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string settingsPath = Path.Combine(appData, AppDataFolderName, "settings.json");

                // Builds before this one wrote to %APPDATA%\KLT: copy that file once, then use
                // the single KuLT location for both reads and writes.
                string legacyPath = Path.Combine(appData, "KLT", "settings.json");
                if (!File.Exists(settingsPath) && File.Exists(legacyPath))
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
                        File.Copy(legacyPath, settingsPath);
                    }
                    catch
                    {
                        return legacyPath;
                    }
                }

                return settingsPath;
            }
        }
    }

    public static AppSettings LoadSettings()
    {
        try
        {
            string path = SettingsFile;
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null) return loaded;
            }
        }
        catch { }

        return new AppSettings();
    }

    public static void SaveSettings(AppSettings settings)
    {
        try
        {
            string targetPath = SettingsFile;
            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(targetPath, json);
        }
        catch
        {
            // Fallback to AppData if writing to application directory failed
            try
            {
                string appDataFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppDataFolderName, "settings.json");
                string? dir = Path.GetDirectoryName(appDataFile);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var json = JsonSerializer.Serialize(settings, JsonOptions);
                File.WriteAllText(appDataFile, json);
            }
            catch { }
        }
    }

    public static void ApplyAccent(string colorName)
    {
        if (!AccentPalettes.TryGetValue(colorName, out var palette))
        {
            palette = AccentPalettes["Kontakt Orange"];
            colorName = "Kontakt Orange";
        }

        var app = System.Windows.Application.Current;
        if (app == null) return;

        var accentBrush = new SolidColorBrush(palette.Accent);
        accentBrush.Freeze();
        var hoverBrush = new SolidColorBrush(palette.Hover);
        hoverBrush.Freeze();
        var subtleBrush = new SolidColorBrush(palette.Subtle);
        subtleBrush.Freeze();

        // 1. Root application resources
        app.Resources["AccentColor"] = palette.Accent;
        app.Resources["AccentHoverColor"] = palette.Hover;
        app.Resources["AccentSubtleColor"] = palette.Subtle;

        app.Resources["AccentBrush"] = accentBrush;
        app.Resources["AccentHoverBrush"] = hoverBrush;
        app.Resources["AccentSubtleBrush"] = subtleBrush;

        // 2. Merged application dictionaries
        foreach (var dict in app.Resources.MergedDictionaries)
        {
            dict["AccentColor"] = palette.Accent;
            dict["AccentHoverColor"] = palette.Hover;
            dict["AccentSubtleColor"] = palette.Subtle;

            dict["AccentBrush"] = accentBrush;
            dict["AccentHoverBrush"] = hoverBrush;
            dict["AccentSubtleBrush"] = subtleBrush;
        }

        // 3. Update all active windows to force an immediate visual tree resource re-evaluation
        foreach (Window window in app.Windows)
        {
            window.Resources["AccentColor"] = palette.Accent;
            window.Resources["AccentHoverColor"] = palette.Hover;
            window.Resources["AccentSubtleColor"] = palette.Subtle;

            window.Resources["AccentBrush"] = accentBrush;
            window.Resources["AccentHoverBrush"] = hoverBrush;
            window.Resources["AccentSubtleBrush"] = subtleBrush;
        }
    }
}
