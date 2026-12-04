namespace KLT.Tests;

using System.IO;
using KLT.App.Themes;
using Xunit;

public class SettingsJsonTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KuLT-settings-" + Guid.NewGuid().ToString("N"));

    public SettingsJsonTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private string PathFor(string name) => Path.Combine(_root, name);

    [Fact]
    public void RoundTripsEveryField()
    {
        string path = PathFor("export.json");

        var settings = new AppSettings
        {
            AccentColorName = "Cyber Sky",
            Language = "fr-FR",
            DefaultSourceFolder = @"C:\Libraries",
            DefaultDestinationFolder = @"D:\Converted",
            RememberLastFolders = false,
            LastBrowserFolder = @"C:\Libraries\Brass",
            DefaultDitherProfileId = 3,
            DefaultPipelineEngine = "OnDisk",
            DefaultCreateSubfolder = false,
            DefaultCleanWorkFiles = false,
            RecentFolders = new List<string> { @"C:\A", @"C:\B" }
        };

        AppSettingsJson.Write(path, settings);

        Assert.True(AppSettingsJson.TryRead(path, out var loaded, out string error), error);
        Assert.Equal("Cyber Sky", loaded.AccentColorName);
        Assert.Equal("fr-FR", loaded.Language);
        Assert.Equal(@"C:\Libraries", loaded.DefaultSourceFolder);
        Assert.Equal(@"D:\Converted", loaded.DefaultDestinationFolder);
        Assert.False(loaded.RememberLastFolders);
        Assert.Equal(@"C:\Libraries\Brass", loaded.LastBrowserFolder);
        Assert.Equal(3, loaded.DefaultDitherProfileId);
        Assert.Equal("OnDisk", loaded.DefaultPipelineEngine);
        Assert.False(loaded.DefaultCreateSubfolder);
        Assert.False(loaded.DefaultCleanWorkFiles);
        Assert.Equal(new[] { @"C:\A", @"C:\B" }, loaded.RecentFolders);
        Assert.Equal(AppSettingsJson.CurrentSchemaVersion, loaded.SettingsSchemaVersion);
    }

    [Fact]
    public void RefusesAFileThatIsNotJson()
    {
        string path = PathFor("broken.json");
        File.WriteAllText(path, "{ this is not json");

        Assert.False(AppSettingsJson.TryRead(path, out _, out string error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void RefusesAFileFromANewerRelease()
    {
        string path = PathFor("future.json");
        File.WriteAllText(path, "{ \"SettingsSchemaVersion\": 99 }");

        Assert.False(AppSettingsJson.TryRead(path, out _, out string error));
        Assert.Contains("newer", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingFieldsFallBackToTheDefaults()
    {
        string path = PathFor("minimal.json");
        File.WriteAllText(path, "{}");

        Assert.True(AppSettingsJson.TryRead(path, out var loaded, out string error), error);
        Assert.Equal("Kontakt Orange", loaded.AccentColorName);
        Assert.Equal("en-US", loaded.Language);
        Assert.True(loaded.RememberLastFolders);
        Assert.Equal(AppSettingsJson.CurrentSchemaVersion, loaded.SettingsSchemaVersion);
    }

    [Fact]
    public void UnknownFieldsAreIgnored()
    {
        string path = PathFor("unknown.json");
        File.WriteAllText(path, "{ \"Language\": \"it-IT\", \"SomethingFromTheFuture\": [1, 2, 3] }");

        Assert.True(AppSettingsJson.TryRead(path, out var loaded, out string error), error);
        Assert.Equal("it-IT", loaded.Language);
    }

    [Fact]
    public void BackupKeepsACopyOfTheLiveFile()
    {
        string live = PathFor("settings.json");
        File.WriteAllText(live, "{\"Language\":\"de-DE\"}");

        AppSettingsJson.Backup(live);

        Assert.True(File.Exists(live + ".bak"));
        Assert.Contains("de-DE", File.ReadAllText(live + ".bak"));
    }
}
