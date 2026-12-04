namespace KLT.Application.Tasks;

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

public sealed partial class UserTask : ObservableObject
{
    private readonly CancellationTokenSource _cts = new();

    public Guid Id { get; } = Guid.NewGuid();
    public string Title { get; }
    public string TaskType { get; }
    public string SourceDescription { get; }
    public string DestinationDescription { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Elapsed))]
    [NotifyPropertyChangedFor(nameof(FormattedDuration))]
    private TaskStatus _status = TaskStatus.Queued;

    [ObservableProperty]
    private TaskProgress _progress = new();

    public DateTime QueuedAt { get; } = DateTime.Now;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Elapsed))]
    [NotifyPropertyChangedFor(nameof(FormattedDuration))]
    private DateTime? _startedAt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Elapsed))]
    [NotifyPropertyChangedFor(nameof(FormattedDuration))]
    private DateTime? _completedAt;

    public TimeSpan Elapsed
    {
        get
        {
            if (StartedAt == null) return TimeSpan.Zero;
            return (CompletedAt ?? DateTime.Now) - StartedAt.Value;
        }
    }

    public string FormattedDuration
    {
        get
        {
            var elapsed = Elapsed;
            if (elapsed == TimeSpan.Zero && Status == TaskStatus.Queued) return "—";
            return elapsed.TotalHours >= 1
                ? elapsed.ToString(@"hh\:mm\:ss")
                : elapsed.ToString(@"mm\:ss");
        }
    }

    public List<string> ExecutionLogs { get; } = new();

    public void Log(string message)
    {
        string entry = $"[{DateTime.Now:HH:mm:ss}] {message}";
        lock (ExecutionLogs)
        {
            ExecutionLogs.Add(entry);
        }
        try
        {
            // The install directory can be read-only (Program Files): task logs belong to the
            // user profile, not next to the executable.
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();

            string logDir = Path.Combine(root, "KuLT", "logs");
            if (!Directory.Exists(logDir)) Directory.CreateDirectory(logDir);
            File.AppendAllText(Path.Combine(logDir, $"klt_task_{DateTime.Now:yyyyMMdd}.log"), entry + Environment.NewLine);
        }
        catch { }
    }

    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();

    private readonly Func<IProgress<TaskProgress>, CancellationToken, Task> _workItem;

    public event Action<UserTask>? StatusChanged;
    public event Action<UserTask, TaskProgress>? ProgressChanged;

    public UserTask(
        string title,
        string taskType,
        string source,
        string destination,
        Func<IProgress<TaskProgress>, CancellationToken, Task> workItem)
    {
        Title = title;
        TaskType = taskType;
        SourceDescription = source;
        DestinationDescription = destination;
        _workItem = workItem;
    }

    public void Cancel()
    {
        if (Status == TaskStatus.Running)
        {
            Status = TaskStatus.Cancelling;
            StatusChanged?.Invoke(this);
            _cts.Cancel();
        }
        else if (Status == TaskStatus.Queued)
        {
            Status = TaskStatus.Cancelled;
            StatusChanged?.Invoke(this);
            _cts.Cancel();
        }
    }

    internal async Task ExecuteAsync()
    {
        if (_cts.IsCancellationRequested)
        {
            Status = TaskStatus.Cancelled;
            CompletedAt = DateTime.Now;
            StatusChanged?.Invoke(this);
            return;
        }

        Status = TaskStatus.Running;
        StartedAt = DateTime.Now;
        Log($"Started task: '{Title}' (Type: {TaskType})");
        StatusChanged?.Invoke(this);

        var progressReporter = new Progress<TaskProgress>(p =>
        {
            Progress = p;
            if (!string.IsNullOrEmpty(p.LogEntry))
            {
                Log(p.LogEntry);
            }
            ProgressChanged?.Invoke(this, p);
        });

        try
        {
            await _workItem(progressReporter, _cts.Token);

            if (_cts.IsCancellationRequested)
            {
                Status = TaskStatus.Cancelled;
            }
            else if (Errors.Count > 0)
            {
                Status = TaskStatus.CompletedWithErrors;
            }
            else
            {
                Status = TaskStatus.Completed;
            }
        }
        catch (OperationCanceledException)
        {
            Status = TaskStatus.Cancelled;
        }
        catch (Exception ex)
        {
            Errors.Add(ex.Message);
            Status = TaskStatus.Failed;
        }
        finally
        {
            CompletedAt = DateTime.Now;
            Log($"Finished task: '{Title}' with status {Status} in {FormattedDuration}.");
            StatusChanged?.Invoke(this);
            _cts.Dispose();
        }
    }
}
