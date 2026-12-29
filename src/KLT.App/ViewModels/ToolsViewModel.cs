namespace KLT.App.ViewModels;

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public partial class ToolsViewModel : ObservableObject
{
    [ObservableProperty]
    private string _statusMessage = "Select a tool below to process standalone archives or convert audio files.";

    public Action<string?>? OnOpenAudioConverter { get; set; }
    public Action? OnUnpackNkx { get; set; }
    public Action? OnPackNkx { get; set; }
    public Action? OnUnpackNkr { get; set; }
    public Action? OnCreateNicnt { get; set; }
    public Action? OnEditNicnt { get; set; }
    public Action? OnExtractInstrument { get; set; }
    public Action? OnUpdateKeyDatabase { get; set; }

    [RelayCommand]
    public void OpenAudioConverter()
    {
        if (OnOpenAudioConverter != null)
        {
            OnOpenAudioConverter.Invoke(null);
        }
        else
        {
            StatusMessage = "Audio Converter & Exporter opened.";
        }
    }

    [RelayCommand]
    public void UnpackNkx()
    {
        if (OnUnpackNkx != null)
        {
            OnUnpackNkx.Invoke();
        }
        else
        {
            StatusMessage = "NKX Monolith Unpacker launched.";
        }
    }

    [RelayCommand]
    public void PackNkx()
    {
        if (OnPackNkx != null)
        {
            OnPackNkx.Invoke();
        }
        else
        {
            StatusMessage = "NKX Monolith Repacker launched.";
        }
    }

    [RelayCommand]
    public void UnpackNkr()
    {
        if (OnUnpackNkr != null)
        {
            OnUnpackNkr.Invoke();
        }
        else
        {
            StatusMessage = "NKR Resource Container Utility launched.";
        }
    }

    [RelayCommand]
    public void CreateNicnt()
    {
        if (OnCreateNicnt != null)
        {
            OnCreateNicnt.Invoke();
        }
        else
        {
            StatusMessage = "NICNT & Wallpaper Generator (Creator) launched.";
        }
    }

    [RelayCommand]
    public void EditNicnt()
    {
        if (OnEditNicnt != null)
        {
            OnEditNicnt.Invoke();
        }
        else
        {
            StatusMessage = "NICNT Container & XML Editor launched.";
        }
    }

    [RelayCommand]
    public void ExtractInstrument()
    {
        if (OnExtractInstrument != null)
        {
            OnExtractInstrument.Invoke();
        }
        else
        {
            StatusMessage = "NKI Instrument Extractor launched.";
        }
    }

    [RelayCommand]
    public void UpdateKeyDatabase()
    {
        if (OnUpdateKeyDatabase != null)
        {
            OnUpdateKeyDatabase.Invoke();
        }
        else
        {
            StatusMessage = "Update Library Database launched.";
        }
    }
}
