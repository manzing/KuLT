namespace KLT.App.Localization;

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;

using CommunityToolkit.Mvvm.ComponentModel;

public partial class LanguageOption : ObservableObject
{
    public string Code { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Tag { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected;

    public LanguageOption() { }

    public LanguageOption(string code, string displayName, string tag)
    {
        Code = code;
        DisplayName = displayName;
        Tag = tag;
    }
}

/// <summary>
/// Central manager for UI internationalization / localization in KLT.
/// Dynamically updates WPF merged resource dictionaries and notifies data bindings.
/// </summary>
public sealed class LocalizationManager : INotifyPropertyChanged
{
    public static LocalizationManager Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<LanguageOption> SupportedLanguages { get; } = new List<LanguageOption>
    {
        new("en-US", "English", "EN"),
        new("fr-FR", "Français", "FR"),
        new("de-DE", "Deutsch", "DE"),
        new("es-ES", "Español", "ES"),
        new("it-IT", "Italiano", "IT")
    };

    private string _currentLanguageCode = "en-US";
    private ResourceDictionary? _currentStringDictionary;

    public string CurrentLanguageCode
    {
        get => _currentLanguageCode;
        private set
        {
            if (_currentLanguageCode != value)
            {
                _currentLanguageCode = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguageCode)));
            }
        }
    }

    public string this[string key]
    {
        get
        {
            if (Application.Current != null && Application.Current.Resources.Contains(key))
            {
                return Application.Current.Resources[key] as string ?? key;
            }
            return key;
        }
    }

    public static string GetString(string key, string fallback = "")
    {
        if (Application.Current != null && Application.Current.Resources.Contains(key))
        {
            return Application.Current.Resources[key] as string ?? (string.IsNullOrEmpty(fallback) ? key : fallback);
        }
        return string.IsNullOrEmpty(fallback) ? key : fallback;
    }

    public void SetLanguage(string languageCode)
    {
        var targetOption = SupportedLanguages.FirstOrDefault(l =>
            string.Equals(l.Code, languageCode, StringComparison.OrdinalIgnoreCase) ||
            languageCode.StartsWith(l.Code[..2], StringComparison.OrdinalIgnoreCase));

        string resolvedCode = targetOption?.Code ?? "en-US";
        CurrentLanguageCode = resolvedCode;

        try
        {
            var culture = new CultureInfo(resolvedCode);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }
        catch { }

        var app = Application.Current;
        if (app == null) return;

        string dictUri = $"Resources/Strings.{resolvedCode}.xaml";
        try
        {
            var newDict = new ResourceDictionary
            {
                Source = new Uri(dictUri, UriKind.Relative)
            };

            // Remove previous strings dictionary if present
            if (_currentStringDictionary != null && app.Resources.MergedDictionaries.Contains(_currentStringDictionary))
            {
                app.Resources.MergedDictionaries.Remove(_currentStringDictionary);
            }
            else
            {
                var existing = app.Resources.MergedDictionaries.FirstOrDefault(d =>
                    d.Source != null && d.Source.OriginalString.Contains("Strings."));
                if (existing != null)
                {
                    app.Resources.MergedDictionaries.Remove(existing);
                }
            }

            app.Resources.MergedDictionaries.Add(newDict);
            _currentStringDictionary = newDict;

            // Notify all indexer bindings that localized strings changed
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load localization dictionary '{dictUri}': {ex.Message}");
        }
    }
}
