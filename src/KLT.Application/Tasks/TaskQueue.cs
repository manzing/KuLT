namespace KLT.Application.Tasks;

using System.Collections.Concurrent;

public sealed class TaskQueue : IDisposable
{
    private static readonly Lazy<TaskQueue> _instance = new(() => new TaskQueue());
    public static TaskQueue Default => _instance.Value;

    private readonly ConcurrentQueue<UserTask> _queue = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _workerTask;

    private readonly object _lock = new();
    private bool _disposed;
    public UserTask? ActiveTask { get; private set; }

    private readonly List<UserTask> _history = new();
    public IReadOnlyList<UserTask> History
    {
        get
        {
            lock (_lock) return _history.ToList();
        }
    }

    public event Action<UserTask>? TaskEnqueued;
    public event Action<UserTask?>? ActiveTaskChanged;
    public event Action<UserTask>? TaskCompleted;

    public TaskQueue()
    {
        _workerTask = Task.Run(ProcessQueueAsync);
    }

    public void Enqueue(UserTask task)
    {
        lock (_lock)
        {
            _history.Add(task);
            if (_history.Count > 100)
            {
                _history.RemoveAt(0);
            }
        }

        _queue.Enqueue(task);
        _signal.Release();
        TaskEnqueued?.Invoke(task);
    }

    public void CancelActiveTask()
    {
        ActiveTask?.Cancel();
    }

    public void CancelTask(Guid id)
    {
        lock (_lock)
        {
            if (ActiveTask?.Id == id)
            {
                ActiveTask.Cancel();
                return;
            }

            var item = _history.FirstOrDefault(t => t.Id == id);
            item?.Cancel();
        }
    }

    private async Task ProcessQueueAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await _signal.WaitAsync(_cts.Token);

                if (_queue.TryDequeue(out var task))
                {
                    if (task.Status == TaskStatus.Cancelled)
                    {
                        continue;
                    }

                    ActiveTask = task;
                    ActiveTaskChanged?.Invoke(ActiveTask);

                    await task.ExecuteAsync();

                    ActiveTask = null;
                    ActiveTaskChanged?.Invoke(null);
                    TaskCompleted?.Invoke(task);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Continue loop
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _cts.Cancel();
        try { _signal.Release(); } catch (ObjectDisposedException) { }

        // Free the primitives only once the worker has observed the cancellation: disposing them
        // while it was still waiting threw ObjectDisposedException at shutdown. No blocking wait,
        // the process is exiting anyway.
        _workerTask.ContinueWith(
            _ =>
            {
                _cts.Dispose();
                _signal.Dispose();
            },
            TaskScheduler.Default);
    }
}
