namespace KLT.App.Themes;

using System;
using System.IO;
using System.Text.Json;

/// <summary>
/// Reads and writes <see cref="AppSettings"/> as JSON, independently of the live settings file,
/// so exporting and importing cannot corrupt it. Unknown properties are ignored, missing ones keep
/// their defaults, and a file written by a newer release is refused instead of being half-read.
/// </summary>
public static class AppSettingsJson
{
    public const int CurrentSchemaVersion = 1;

    public static bool TryRead(string path, out AppSettings settings, out string error)
    {
        settings = new AppSettings();
        error = string.Empty;

        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                error = "The file does not exist.";
                return false;
            }

            string json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, ThemeManager.JsonOptions);
            if (loaded == null)
            {
                error = "The file is empty or is not a KuLT settings file.";
                return false;
            }

            if (loaded.SettingsSchemaVersion > CurrentSchemaVersion)
            {
                error = $"The file was written by a newer version of KuLT (format {loaded.SettingsSchemaVersion}).";
                return false;
            }

            loaded.SettingsSchemaVersion = CurrentSchemaVersion;
            settings = loaded;
            return true;
        }
        catch (JsonException ex)
        {
            error = "The file is not valid JSON: " + ex.Message;
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static void Write(string path, AppSettings settings)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        settings.SettingsSchemaVersion = CurrentSchemaVersion;
        string json = JsonSerializer.Serialize(settings, ThemeManager.JsonOptions);
        File.WriteAllText(path, json);
    }

    /// <summary>Keeps a copy of the live settings next to it before an import overwrites them.</summary>
    public static void Backup(string livePath)
    {
        if (string.IsNullOrWhiteSpace(livePath) || !File.Exists(livePath)) return;

        try
        {
            File.Copy(livePath, livePath + ".bak", overwrite: true);
        }
        catch
        {
            // A missing backup must not block the import.
        }
    }
}
