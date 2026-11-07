namespace KLT.App.ViewModels;

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KLT.Application.Audio;
using KLT.Application.Explorer;

public partial class AudioPlayerViewModel : ObservableObject
{
    private readonly AudioPlayerService _audioPlayerService = new();
    private readonly MediaPlayer _mediaPlayer = new();
    private readonly DispatcherTimer _timer;
    private bool _isUserSeeking;
    private int _seekCounter;

    [ObservableProperty]
    private bool _isVisible;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private bool _isPaused;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _formatBadge = "AUDIO";

    [ObservableProperty]
    private string _audioSpecs = string.Empty;

    [ObservableProperty]
    private string _currentTimeText = "00:00";

    [ObservableProperty]
    private string _totalDurationText = "00:00";

    [ObservableProperty]
    private double _positionSeconds;

    [ObservableProperty]
    private double _totalDurationSeconds = 1.0;

    [ObservableProperty]
    private double _volume = 0.85;

    [ObservableProperty]
    private bool _isMuted;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private ExplorerItem? _currentItem;

    public AudioPlayerViewModel()
    {
        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _timer.Tick += Timer_Tick;

        _mediaPlayer.MediaOpened += MediaPlayer_MediaOpened;
        _mediaPlayer.MediaEnded += MediaPlayer_MediaEnded;
        _mediaPlayer.MediaFailed += MediaPlayer_MediaFailed;
        _mediaPlayer.Volume = _volume;
    }

    partial void OnVolumeChanged(double value)
    {
        if (!_isMuted)
        {
            _mediaPlayer.Volume = Math.Clamp(value, 0.0, 1.0);
        }
    }

    partial void OnIsMutedChanged(bool value)
    {
        _mediaPlayer.IsMuted = value;
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (_isUserSeeking || !IsPlaying) return;

        var pos = _mediaPlayer.Position;
        PositionSeconds = pos.TotalSeconds;
        CurrentTimeText = FormatTimeSpan(pos);
    }

    private void MediaPlayer_MediaOpened(object? sender, EventArgs e)
    {
        IsLoading = false;
        if (_mediaPlayer.NaturalDuration.HasTimeSpan)
        {
            var duration = _mediaPlayer.NaturalDuration.TimeSpan;
            TotalDurationSeconds = Math.Max(0.1, duration.TotalSeconds);
            TotalDurationText = FormatTimeSpan(duration);
        }
        else
        {
            TotalDurationSeconds = 1.0;
            TotalDurationText = "--:--";
        }

        _mediaPlayer.Play();
        IsPlaying = true;
        IsPaused = false;
        _timer.Start();
    }

    private void MediaPlayer_MediaEnded(object? sender, EventArgs e)
    {
        Stop();
    }

    private void MediaPlayer_MediaFailed(object? sender, ExceptionEventArgs e)
    {
        IsLoading = false;
        IsPlaying = false;
        IsPaused = false;
        _timer.Stop();
        StatusMessage = $"Playback error: {e.ErrorException?.Message ?? "Unsupported codec or format"}";
    }

    public async Task PlayAudioItemAsync(ExplorerItem item, ExplorerService explorerService)
    {
        if (CurrentItem == item && IsPaused)
        {
            Play();
            return;
        }

        Stop();

        CurrentItem = item;
        Title = item.Name;
        StatusMessage = null;
        IsVisible = true;
        IsLoading = true;

        string ext = Path.GetExtension(item.Name).ToUpperInvariant().TrimStart('.');
        FormatBadge = string.IsNullOrEmpty(ext) ? "AUDIO" : ext;
        AudioSpecs = item.AudioSummary ?? string.Empty;

        try
        {
            string audioPath = await _audioPlayerService.PrepareAudioForPlaybackAsync(item, explorerService);

            if (!File.Exists(audioPath))
            {
                StatusMessage = "Audio preview file could not be prepared.";
                IsLoading = false;
                return;
            }

            _mediaPlayer.Close();
            _mediaPlayer.Open(new Uri(audioPath, UriKind.Absolute));
        }
        catch (Exception ex)
        {
            IsLoading = false;
            StatusMessage = $"Error: {ex.Message}";
        }
    }

    [RelayCommand]
    public void TogglePlay()
    {
        if (IsPlaying)
        {
            Pause();
        }
        else
        {
            Play();
        }
    }

    [RelayCommand]
    public void Play()
    {
        if (CurrentItem == null) return;
        _mediaPlayer.Play();
        IsPlaying = true;
        IsPaused = false;
        _timer.Start();
    }

    [RelayCommand]
    public void Pause()
    {
        _mediaPlayer.Pause();
        IsPlaying = false;
        IsPaused = true;
        _timer.Stop();
    }

    [RelayCommand]
    public void Stop()
    {
        _mediaPlayer.Stop();
        _mediaPlayer.Position = TimeSpan.Zero;
        IsPlaying = false;
        IsPaused = false;
        _timer.Stop();
        PositionSeconds = 0;
        CurrentTimeText = "00:00";
    }

    [RelayCommand]
    public void Close()
    {
        Stop();
        _mediaPlayer.Close();
        IsVisible = false;
        CurrentItem = null;
    }

    [RelayCommand]
    public void ToggleMute()
    {
        IsMuted = !IsMuted;
    }

    partial void OnPositionSecondsChanged(double value)
    {
        if (_isUserSeeking)
        {
            CurrentTimeText = FormatTimeSpan(TimeSpan.FromSeconds(value));
        }
    }

    public void OnSeekStart()
    {
        _isUserSeeking = true;
    }

    public void OnSeeking(double newPositionSeconds)
    {
        _isUserSeeking = true;
        PositionSeconds = newPositionSeconds;
        CurrentTimeText = FormatTimeSpan(TimeSpan.FromSeconds(newPositionSeconds));
    }

    public async void OnSeekEnd(double newPositionSeconds)
    {
        int seekId = Interlocked.Increment(ref _seekCounter);
        _mediaPlayer.Position = TimeSpan.FromSeconds(newPositionSeconds);
        PositionSeconds = newPositionSeconds;
        CurrentTimeText = FormatTimeSpan(TimeSpan.FromSeconds(newPositionSeconds));

        // Media Foundation / DirectShow seeks asynchronously.
        // Wait briefly before clearing _isUserSeeking so Timer_Tick doesn't snap back to stale position.
        await Task.Delay(300);
        if (seekId == _seekCounter)
        {
            _isUserSeeking = false;
        }
    }

    private static string FormatTimeSpan(TimeSpan ts)
    {
        if (ts.TotalHours >= 1)
        {
            return ts.ToString(@"hh\:mm\:ss");
        }
        return ts.ToString(@"mm\:ss");
    }
}
