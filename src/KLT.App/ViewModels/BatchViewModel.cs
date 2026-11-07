namespace KLT.App.ViewModels;

using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KLT.Application.Conversion;
using KLT.Application.Tasks;

public partial class BatchLibraryItem : ObservableObject
{
    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _sourcePath = string.Empty;

    [ObservableProperty]
    private string _destinationPath = string.Empty;

    [ObservableProperty]
    private string _status = "Queued"; // Queued, Processing, Completed, Error

    [ObservableProperty]
    private double _progressPercent = 0;
}

public partial class BatchViewModel : ObservableObject
{
    private readonly LibraryConversionService _conversionService = new();

    public ObservableCollection<BatchLibraryItem> Queue { get; } = new();

    [ObservableProperty]
    private BatchLibraryItem? _selectedItem;

    [ObservableProperty]
    private string _statusText = "Batch queue idle (0 libraries queued)";

    [ObservableProperty]
    private bool _isProcessing = false;

    [RelayCommand]
    public void AddLibraryFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Select Library to Add to Queue"
        };
        if (dialog.ShowDialog() == true)
        {
            string path = dialog.FolderName;
            string name = Path.GetFileName(path.TrimEnd('\\', '/'));
            Queue.Add(new BatchLibraryItem
            {
                Name = name,
                SourcePath = path,
                DestinationPath = path + "_16bit",
                Status = "Queued"
            });
            UpdateStatus();
        }
    }

    [RelayCommand]
    public void ImportListFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import Text List of Library Paths",
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*"
        };
        if (dialog.ShowDialog() == true)
        {
            try
            {
                var lines = File.ReadAllLines(dialog.FileName);
                int added = 0;
                foreach (var line in lines)
                {
                    string trimmed = line.Trim();
                    if (!string.IsNullOrEmpty(trimmed) && Directory.Exists(trimmed))
                    {
                        Queue.Add(new BatchLibraryItem
                        {
                            Name = Path.GetFileName(trimmed.TrimEnd('\\', '/')),
                            SourcePath = trimmed,
                            DestinationPath = trimmed + "_16bit",
                            Status = "Queued"
                        });
                        added++;
                    }
                }
                UpdateStatus();
            }
            catch { }
        }
    }

    [RelayCommand]
    public void RemoveSelected()
    {
        if (SelectedItem != null)
        {
            Queue.Remove(SelectedItem);
            UpdateStatus();
        }
    }

    [RelayCommand]
    public void ClearQueue()
    {
        Queue.Clear();
        UpdateStatus();
    }

    private static void SafeDispatch(Action action)
    {
        if (Application.Current?.Dispatcher != null)
        {
            Application.Current.Dispatcher.InvokeAsync(action);
        }
        else
        {
            action();
        }
    }

    [RelayCommand]
    public void StartBatch()
    {
        var itemsToProcess = Queue.Where(i => i.Status != "Completed").ToList();
        if (itemsToProcess.Count == 0)
        {
            StatusText = "No pending libraries in queue to convert.";
            return;
        }

        IsProcessing = true;
        StatusText = $"Enqueuing {itemsToProcess.Count} libraries into sequential Task Queue...";

        foreach (var item in itemsToProcess)
        {
            item.Status = "Queued";
            item.ProgressPercent = 0;

            var options = new LibraryConversionOptions
            {
                SourceDirectory = item.SourcePath,
                DestinationDirectory = item.DestinationPath,
                WorkflowMode = ConversionWorkflowMode.Simple,
                ReSamplerProfileId = 6,
                PipelineEngine = PipelineEngineType.InRam,
                EnableDummyFill = true,
                CleanWorkFiles = true,
                CheckPathLengths = true,
                PauseAfterNkx = false
            };

            var task = new UserTask(
                $"Batch Convert: {item.Name}",
                "BatchConversion",
                item.SourcePath,
                item.DestinationPath,
                async (progress, ct) =>
                {
                    SafeDispatch(() =>
                    {
                        item.Status = "Processing";
                        StatusText = $"Batch converting: '{item.Name}'...";
                    });

                    var progressBridge = new Progress<TaskProgress>(p =>
                    {
                        SafeDispatch(() =>
                        {
                            item.ProgressPercent = p.FormattedPercent;
                        });
                        progress.Report(p);
                    });

                    try
                    {
                        var result = await _conversionService.ConvertLibraryAsync(options, progressBridge, ct);

                        SafeDispatch(() =>
                        {
                            if (result.IsSuccess)
                            {
                                item.Status = "Completed";
                                item.ProgressPercent = 100;
                            }
                            else
                            {
                                item.Status = "Error";
                            }
                            UpdateStatus();
                        });
                    }
                    catch (OperationCanceledException)
                    {
                        SafeDispatch(() =>
                        {
                            item.Status = "Cancelled";
                            UpdateStatus();
                        });
                        throw;
                    }
                    catch (Exception)
                    {
                        SafeDispatch(() =>
                        {
                            item.Status = "Error";
                            UpdateStatus();
                        });
                        throw;
                    }
                }
            );

            TaskQueue.Default.Enqueue(task);
        }

        UpdateStatus();
    }

    private void UpdateStatus()
    {
        int total = Queue.Count;
        int completed = Queue.Count(i => i.Status == "Completed");
        int processing = Queue.Count(i => i.Status == "Processing");
        int queued = Queue.Count(i => i.Status == "Queued");

        if (processing > 0)
        {
            StatusText = $"Batch running: {completed}/{total} completed ({queued} pending in queue).";
        }
        else if (completed == total && total > 0)
        {
            StatusText = $"Batch complete: all {total} libraries converted successfully.";
            IsProcessing = false;
        }
        else
        {
            StatusText = $"Batch queue: {total} libraries queued ({completed} completed).";
            IsProcessing = false;
        }
    }
}
