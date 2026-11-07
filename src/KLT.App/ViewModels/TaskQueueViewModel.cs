namespace KLT.App.ViewModels;

using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KLT.Application.Tasks;

public partial class TaskQueueViewModel : ObservableObject
{
    private readonly TaskQueue _queue;

    [ObservableProperty]
    private bool _hasActiveTask;

    [ObservableProperty]
    private string _activeTitle = "Idle";

    [ObservableProperty]
    private string _currentItemName = string.Empty;

    [ObservableProperty]
    private double _progressPercent = 0;

    [ObservableProperty]
    private string _progressSummary = string.Empty;

    [ObservableProperty]
    private bool _isPanelExpanded = false;

    public ObservableCollection<UserTask> TaskHistory { get; } = new();

    public TaskQueueViewModel(TaskQueue? queue = null)
    {
        _queue = queue ?? TaskQueue.Default;

        _queue.ActiveTaskChanged += OnActiveTaskChanged;
        _queue.TaskEnqueued += OnTaskEnqueued;
        _queue.TaskCompleted += OnTaskCompleted;
    }

    private void OnTaskEnqueued(UserTask task)
    {
        task.StatusChanged += t =>
        {
            RunOnUI(() =>
            {
                int idx = TaskHistory.IndexOf(t);
                if (idx >= 0)
                {
                    TaskHistory[idx] = t;
                }
            });
        };

        RunOnUI(() =>
        {
            if (!TaskHistory.Contains(task))
            {
                TaskHistory.Insert(0, task);
            }
        });
    }

    private void OnActiveTaskChanged(UserTask? task)
    {
        RunOnUI(() =>
        {
            if (task != null)
            {
                HasActiveTask = true;
                ActiveTitle = task.Title;
                CurrentItemName = task.Progress.CurrentItemName;
                ProgressPercent = task.Progress.FormattedPercent;
                ProgressSummary = task.Progress.Message;

                task.ProgressChanged += (t, p) =>
                {
                    RunOnUI(() =>
                    {
                        CurrentItemName = p.CurrentItemName;
                        ProgressPercent = p.FormattedPercent;
                        ProgressSummary = $"{p.ItemsProcessed} / {p.TotalItems} files — {p.Message}";
                    });
                };
            }
            else
            {
                HasActiveTask = false;
                ActiveTitle = "Idle";
                CurrentItemName = string.Empty;
                ProgressPercent = 0;
                ProgressSummary = string.Empty;
            }
        });
    }

    private void OnTaskCompleted(UserTask task)
    {
        RunOnUI(() =>
        {
            // Trigger refresh on items
        });
    }

    [RelayCommand]
    public void CancelActive()
    {
        _queue.CancelActiveTask();
    }

    [RelayCommand]
    public void ClearCompleted()
    {
        RunOnUI(() =>
        {
            var finishedTasks = TaskHistory
                .Where(t => t.Status is TaskStatus.Completed or TaskStatus.CompletedWithErrors or TaskStatus.Cancelled or TaskStatus.Failed)
                .ToList();
            foreach (var t in finishedTasks)
            {
                TaskHistory.Remove(t);
            }
        });
    }

    [RelayCommand]
    public void TogglePanel()
    {
        IsPanelExpanded = !IsPanelExpanded;
    }

    private void RunOnUI(Action action)
    {
        var app = System.Windows.Application.Current;
        if (app != null && !app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.Invoke(action);
        }
        else
        {
            action();
        }
    }
}
