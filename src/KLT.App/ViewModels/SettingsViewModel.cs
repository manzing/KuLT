namespace KLT.App.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KLT.App.Common;
using KLT.App.Localization;
using KLT.App.Themes;
using KLT.Application.Audio;
using Microsoft.Win32;

public partial class ColorPaletteOption : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string HexCode { get; init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; init; } = null!;

    [ObservableProperty]
    private bool _isSelected;
}

public partial class SettingsViewModel : ObservableObject
{
    public ObservableCollection<ColorPaletteOption> AvailableColors { get; } = new();
    public ObservableCollection<LanguageOption> AvailableLanguages { get; } = new();

    public IReadOnlyList<ReSamplerProfile> ReSamplerProfiles => ReSamplerProfile.AllProfiles;
    public IReadOnlyList<PipelineEngineOption> PipelineEngines => PipelineEngineOption.AllEngines;

    public string AppVersionDisplay => AppInfo.Display;

    /// <summary>Full identity line for the settings footer: version, real OS build and process architecture.</summary>
    public string AppInfoLine { get; } = BuildAppInfoLine();

    private static string BuildAppInfoLine()
    {
        string os = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? $"Windows {Environment.OSVersion.Version}"
            : RuntimeInformation.OSDescription;
        string architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        return $"KuLT {AppInfo.Display} • {os} • {architecture}";
    }

    [ObservableProperty]
    private string _currentAccentName = "Kontakt Orange";

    [ObservableProperty]
    private LanguageOption? _selectedLanguage;

    [ObservableProperty]
    private string _currentLanguageCode = "en-US";

    [ObservableProperty]
    private AppMode _startupMode = AppMode.Browser;

    [ObservableProperty]
    private string _defaultSourceFolder = string.Empty;

    [ObservableProperty]
    private string _defaultDestinationFolder = string.Empty;

    [ObservableProperty]
    private bool _rememberLastFolders = true;

    [ObservableProperty]
    private ReSamplerProfile _selectedDitherProfile;

    [ObservableProperty]
    private PipelineEngineOption _selectedPipelineEngine;

    [ObservableProperty]
    private bool _defaultCreateSubfolder = true;

    [ObservableProperty]
    private bool _defaultCleanWorkFiles = true;

    [ObservableProperty]
    private bool _isPortableMode = true;

    [ObservableProperty]
    private string _storageModeDisplay = string.Empty;

    [ObservableProperty]
    private string _feedbackMessage = "Preferences are saved automatically.";

    private bool _isLoading = false;

    public Action<AppSettings>? OnSettingsUpdated { get; set; }

    public SettingsViewModel()
    {
        _selectedDitherProfile = ReSamplerProfile.AllProfiles.FirstOrDefault(p => p.Id == 6)
                                 ?? ReSamplerProfile.AllProfiles[0];
        _selectedPipelineEngine = PipelineEngineOption.AllEngines[0];

        InitializeColorOptions();
        InitializeLanguageOptions();
        LoadCurrentSettings();
    }

    private void InitializeColorOptions()
    {
        AvailableColors.Add(new ColorPaletteOption
        {
            Name = "Kontakt Orange",
            Subtitle = "Native Instruments Studio Signature",
            HexCode = "#C84E0B",
            AccentBrush = new SolidColorBrush(Color.FromRgb(0xC8, 0x4E, 0x0B))
        });

        AvailableColors.Add(new ColorPaletteOption
        {
            Name = "Cyber Sky",
            Subtitle = "Electric Slate & Calm Cyan",
            HexCode = "#027896",
            AccentBrush = new SolidColorBrush(Color.FromRgb(0x02, 0x78, 0x96))
        });

        AvailableColors.Add(new ColorPaletteOption
        {
            Name = "Acid Green",
            Subtitle = "Studio Emerald & Matrix Calm",
            HexCode = "#0D855E",
            AccentBrush = new SolidColorBrush(Color.FromRgb(0x0D, 0x85, 0x5E))
        });

        AvailableColors.Add(new ColorPaletteOption
        {
            Name = "Electric Violet",
            Subtitle = "Amethyst Studio & Deep Synthwave",
            HexCode = "#6B45B3",
            AccentBrush = new SolidColorBrush(Color.FromRgb(0x6B, 0x45, 0xB3))
        });

        AvailableColors.Add(new ColorPaletteOption
        {
            Name = "Crimson Red",
            Subtitle = "Pro Studio Brick & Muted Red",
            HexCode = "#AF3535",
            AccentBrush = new SolidColorBrush(Color.FromRgb(0xAF, 0x35, 0x35))
        });
    }

    private void InitializeLanguageOptions()
    {
        foreach (var lang in LocalizationManager.Instance.SupportedLanguages)
        {
            AvailableLanguages.Add(lang);
        }
    }

    private void LoadCurrentSettings()
    {
        _isLoading = true;
        try
        {
            var settings = ThemeManager.LoadSettings();
            CurrentAccentName = settings.AccentColorName;
            StartupMode = settings.StartupMode;

            SelectedLanguage = AvailableLanguages.FirstOrDefault(l =>
                string.Equals(l.Code, settings.Language, StringComparison.OrdinalIgnoreCase))
                ?? AvailableLanguages.FirstOrDefault();
            CurrentLanguageCode = SelectedLanguage?.Code ?? "en-US";

            DefaultSourceFolder = settings.DefaultSourceFolder;
            DefaultDestinationFolder = settings.DefaultDestinationFolder;
            RememberLastFolders = settings.RememberLastFolders;

            SelectedDitherProfile = ReSamplerProfiles.FirstOrDefault(p => p.Id == settings.DefaultDitherProfileId)
                                    ?? ReSamplerProfiles.FirstOrDefault(p => p.Id == 6)
                                    ?? ReSamplerProfiles[0];

            SelectedPipelineEngine = PipelineEngines.FirstOrDefault(e => e.Id.Equals(settings.DefaultPipelineEngine, StringComparison.OrdinalIgnoreCase))
                                     ?? PipelineEngines[0];

            DefaultCreateSubfolder = settings.DefaultCreateSubfolder;
            DefaultCleanWorkFiles = settings.DefaultCleanWorkFiles;

            IsPortableMode = ThemeManager.IsPortableMode;
            StorageModeDisplay = IsPortableMode
                ? "Portable Mode (Executable directory)"
                : "Standard Mode (User AppData)";

            UpdateSelectedColorFlag(CurrentAccentName);
            UpdateSelectedLanguageFlag(CurrentLanguageCode);
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void UpdateSelectedLanguageFlag(string selectedCode)
    {
        foreach (var lang in AvailableLanguages)
        {
            lang.IsSelected = string.Equals(lang.Code, selectedCode, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void UpdateSelectedColorFlag(string selectedName)
    {
        foreach (var col in AvailableColors)
        {
            col.IsSelected = string.Equals(col.Name, selectedName, StringComparison.OrdinalIgnoreCase);
        }
    }

    [RelayCommand]
    public void SelectAccent(ColorPaletteOption? option)
    {
        if (option == null) return;
        CurrentAccentName = option.Name;

        UpdateSelectedColorFlag(option.Name);
        ThemeManager.ApplyAccent(option.Name);

        SaveSettings();
        FeedbackMessage = $"Accent color changed to '{option.Name}'.";
    }

    [RelayCommand]
    public void SelectLanguage(LanguageOption? lang)
    {
        if (lang == null) return;
        SelectedLanguage = lang;
        CurrentLanguageCode = lang.Code;
        UpdateSelectedLanguageFlag(lang.Code);
        LocalizationManager.Instance.SetLanguage(lang.Code);

        SaveSettings();
        FeedbackMessage = $"Language changed to '{lang.DisplayName}'.";
    }

    [RelayCommand]
    public void SetStartupMode(string modeStr)
    {
        if (Enum.TryParse<AppMode>(modeStr, ignoreCase: true, out var mode))
        {
            StartupMode = mode;
            SaveSettings();
            FeedbackMessage = $"Default startup screen set to '{mode}'.";
        }
    }

    [RelayCommand]
    public void BrowseDefaultSourceFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Select Default Source Library Folder",
            InitialDirectory = Directory.Exists(DefaultSourceFolder) ? DefaultSourceFolder : string.Empty
        };
        if (dlg.ShowDialog() == true)
        {
            DefaultSourceFolder = dlg.FolderName;
            SaveSettings();
            FeedbackMessage = $"Default source folder updated.";
        }
    }

    [RelayCommand]
    public void BrowseDefaultDestinationFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Select Default Destination Folder",
            InitialDirectory = Directory.Exists(DefaultDestinationFolder) ? DefaultDestinationFolder : string.Empty
        };
        if (dlg.ShowDialog() == true)
        {
            DefaultDestinationFolder = dlg.FolderName;
            SaveSettings();
            FeedbackMessage = $"Default destination folder updated.";
        }
    }

    partial void OnDefaultSourceFolderChanged(string value)
    {
        if (!_isLoading) SaveSettings();
    }

    partial void OnDefaultDestinationFolderChanged(string value)
    {
        if (!_isLoading) SaveSettings();
    }

    partial void OnRememberLastFoldersChanged(bool value)
    {
        if (!_isLoading) SaveSettings();
    }

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (!_isLoading && value != null) SelectLanguage(value);
    }

    partial void OnSelectedDitherProfileChanged(ReSamplerProfile value)
    {
        if (!_isLoading) SaveSettings();
    }

    partial void OnSelectedPipelineEngineChanged(PipelineEngineOption value)
    {
        if (!_isLoading) SaveSettings();
    }

    partial void OnDefaultCreateSubfolderChanged(bool value)
    {
        if (!_isLoading) SaveSettings();
    }

    partial void OnDefaultCleanWorkFilesChanged(bool value)
    {
        if (!_isLoading) SaveSettings();
    }

    private void SaveSettings()
    {
        if (_isLoading) return;

        var settings = ThemeManager.LoadSettings();
        settings.AccentColorName = CurrentAccentName;
        settings.StartupMode = StartupMode;
        if (SelectedLanguage != null)
        {
            settings.Language = SelectedLanguage.Code;
        }

        settings.DefaultSourceFolder = DefaultSourceFolder;
        settings.DefaultDestinationFolder = DefaultDestinationFolder;
        settings.RememberLastFolders = RememberLastFolders;
        settings.DefaultDitherProfileId = SelectedDitherProfile?.Id ?? 6;
        settings.DefaultPipelineEngine = SelectedPipelineEngine?.Id ?? "InRAM";
        settings.DefaultCreateSubfolder = DefaultCreateSubfolder;
        settings.DefaultCleanWorkFiles = DefaultCleanWorkFiles;

        ThemeManager.SaveSettings(settings);
        OnSettingsUpdated?.Invoke(settings);
    }
}
