namespace KLT.App.Views;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KLT.App.ViewModels;
using KLT.Application.Explorer;
using KLT.Application.Extraction;

public partial class BrowserView : UserControl
{
    private MainViewModel? ViewModel => DataContext as MainViewModel;
    private Point _dragStartPoint;
    private bool _isDragging;
    private ExplorerItem? _deferredSingleSelectCandidate;
    private readonly ExplorerTypeAhead _typeAhead = new();
    private string _lastTypeAheadLocation = string.Empty;

    public BrowserView()
    {
        InitializeComponent();
    }

    private void ExplorerGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel != null && sender is DataGrid grid)
        {
            var selected = grid.SelectedItems.Cast<ExplorerItem>().ToList();
            ViewModel.Explorer.OnSelectionChanged(selected);
        }
    }

    private void ExplorerGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel != null && sender is DataGrid grid && grid.SelectedItem is ExplorerItem item)
        {
            _typeAhead.Reset();
            bool navigatesIntoContainer = item.IsDirectory || (item.IsArchive && !item.IsVirtual);
            _ = OpenItemAndKeepGridFocusAsync(item, navigatesIntoContainer);
        }
    }

    private async Task OpenItemAndKeepGridFocusAsync(ExplorerItem item, bool keepGridFocus)
    {
        if (ViewModel == null) return;
        await ViewModel.Explorer.OpenItem(item);
        if (keepGridFocus)
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                ExplorerGrid.Focus();
            });
        }
    }

    private void ContextMenu_PlayAudio_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null && ExplorerGrid.SelectedItem is ExplorerItem item)
        {
            if (item.Kind == ItemKind.AudioFile)
            {
                _ = ViewModel.AudioPlayer.PlayAudioItemAsync(item, ViewModel.Explorer.Service);
            }
        }
    }

    private void BrowserView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.Up or Key.Down or Key.Left or Key.Right
            or Key.PageUp or Key.PageDown or Key.Home or Key.End)
        {
            _typeAhead.Reset();
        }

        // Ctrl+F jumps to the filter box from anywhere in the browser, including the grid.
        if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space && ViewModel != null)
        {
            // If focused on an editable text element, allow normal space typing
            if (e.OriginalSource is TextBox) return;

            // 1. If an audio file is selected in the explorer grid
            if (ExplorerGrid.SelectedItem is ExplorerItem item && item.Kind == ItemKind.AudioFile)
            {
                e.Handled = true;

                if (ViewModel.AudioPlayer.CurrentItem == item && (ViewModel.AudioPlayer.IsPlaying || ViewModel.AudioPlayer.IsPaused))
                {
                    ViewModel.AudioPlayer.TogglePlay();
                }
                else
                {
                    _ = ViewModel.AudioPlayer.PlayAudioItemAsync(item, ViewModel.Explorer.Service);
                }
                return;
            }

            // 2. Or if an audio track is already loaded in the player
            if (ViewModel.AudioPlayer.IsVisible && ViewModel.AudioPlayer.CurrentItem != null)
            {
                e.Handled = true;
                ViewModel.AudioPlayer.TogglePlay();
                return;
            }
        }
    }

    private void BrowserView_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (ViewModel == null || string.IsNullOrEmpty(e.Text))
            return;

        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
            return;

        if (e.OriginalSource is DependencyObject source &&
            (FindVisualParent<TextBoxBase>(source) != null ||
             FindVisualParent<PasswordBox>(source) != null ||
             FindVisualParent<ComboBox>(source) != null ||
             FindVisualParent<MenuBase>(source) != null ||
             FindVisualParent<TreeView>(source) != null))
        {
            return;
        }

        string currentLocation = ViewModel.Explorer.CurrentPathDisplay;
        if (!string.Equals(_lastTypeAheadLocation, currentLocation, StringComparison.Ordinal))
        {
            _typeAhead.Reset();
            _lastTypeAheadLocation = currentLocation;
        }

        var items = ExplorerGrid.Items.OfType<ExplorerItem>().ToList();
        if (items.Count == 0)
            return;

        var current = ExplorerGrid.SelectedItem as ExplorerItem;
        var matched = _typeAhead.ProcessInput(items, current, e.Text);
        if (matched != null)
        {
            SelectAndFocusExplorerItem(matched);
            e.Handled = true;
        }
    }

    private void SelectAndFocusExplorerItem(ExplorerItem item)
    {
        ExplorerGrid.SelectedItems.Clear();
        ExplorerGrid.SelectedItem = item;
        ExplorerGrid.CurrentItem = item;
        if (ExplorerGrid.Columns.Count > 1)
        {
            ExplorerGrid.CurrentCell = new DataGridCellInfo(item, ExplorerGrid.Columns[1]);
        }
        ExplorerGrid.ScrollIntoView(item);

        if (ExplorerGrid.ItemContainerGenerator.ContainerFromItem(item) is DataGridRow row)
        {
            row.Focus();
        }
        else
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (ExplorerGrid.ItemContainerGenerator.ContainerFromItem(item) is DataGridRow realizedRow)
                {
                    realizedRow.Focus();
                }
                else
                {
                    ExplorerGrid.Focus();
                }
            });
        }
    }

    private void AudioTimelineSlider_DragStarted(object sender, DragStartedEventArgs e)
    {
        ViewModel?.AudioPlayer.OnSeekStart();
    }

    private void AudioTimelineSlider_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (sender is Slider slider && ViewModel != null)
        {
            ViewModel.AudioPlayer.OnSeekEnd(slider.Value);
        }
    }

    private void AudioTimelineSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Slider slider && ViewModel != null)
        {
            var originalSource = e.OriginalSource as DependencyObject;
            bool isThumb = originalSource != null && FindVisualParent<Thumb>(originalSource) != null;

            if (isThumb)
            {
                // User clicked directly on the thumb: let native WPF thumb dragging handle it
                ViewModel.AudioPlayer.OnSeekStart();
            }
            else
            {
                // User clicked on the track: jump directly and instantly to the clicked location
                double targetSeconds;
                if (slider.Template.FindName("PART_Track", slider) is Track track)
                {
                    targetSeconds = track.ValueFromPoint(e.GetPosition(track));
                }
                else if (slider.ActualWidth > 0)
                {
                    Point clickPoint = e.GetPosition(slider);
                    double ratio = Math.Clamp(clickPoint.X / slider.ActualWidth, 0.0, 1.0);
                    targetSeconds = slider.Minimum + ratio * (slider.Maximum - slider.Minimum);
                }
                else
                {
                    return;
                }

                targetSeconds = Math.Clamp(targetSeconds, slider.Minimum, slider.Maximum);
                slider.Value = targetSeconds;
                ViewModel.AudioPlayer.OnSeekStart();
                ViewModel.AudioPlayer.OnSeekEnd(targetSeconds);
                e.Handled = true; // Prevent RepeatButton from doing mini incremental page steps
            }
        }
    }

    private void AudioTimelineSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Slider slider && ViewModel != null)
        {
            ViewModel.AudioPlayer.OnSeekEnd(slider.Value);
        }
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child != null)
        {
            if (child is T parent)
                return parent;
            child = child is Visual ? VisualTreeHelper.GetParent(child) : LogicalTreeHelper.GetParent(child);
        }
        return null;
    }

    private void NavigationTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (ViewModel != null && e.NewValue is NavigationNode node && !node.IsRecentGroup)
        {
            ViewModel.Explorer.Navigate(node.Location);
        }
    }

    private void Breadcrumb_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null && sender is Button btn && btn.Tag is NavigationLocation loc)
        {
            ViewModel.Explorer.Navigate(loc);
        }
    }

    private void RecursiveSearchToggle_Changed(object sender, RoutedEventArgs e)
    {
        // A DataGridColumn lives outside the visual tree, so its Visibility is set here rather
        // than through a binding: the "Location" column only makes sense for search results.
        if (LocationColumn is null) return;

        bool enabled = sender is CheckBox box && box.IsChecked == true;
        LocationColumn.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null)
        {
            ViewModel.Explorer.SearchFilter = string.Empty;
        }
    }

    private void ContextMenu_Open_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null && ExplorerGrid.SelectedItem is ExplorerItem item)
        {
            _ = ViewModel.Explorer.OpenItem(item);
        }
    }

    private void ContextMenu_OpenDefault_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null && ExplorerGrid.SelectedItem is ExplorerItem item)
        {
            _ = ViewModel.Explorer.OpenFileDefault(item);
        }
    }

    private void ContextMenu_OpenWith_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null && ExplorerGrid.SelectedItem is ExplorerItem item)
        {
            _ = ViewModel.Explorer.OpenFileWith(item);
        }
    }

    private void ContextMenu_OpenFileLocation_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null && ExplorerGrid.SelectedItem is ExplorerItem item)
        {
            ViewModel.Explorer.OpenContainingFolder(item);
        }
    }

    private void ContextMenu_PinToQuickAccess_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null && ExplorerGrid.SelectedItem is ExplorerItem item)
        {
            string targetPath = item.IsVirtual ? (item.ContainerPath ?? "") : item.FullPath;
            if (Directory.Exists(targetPath))
            {
                ViewModel.PinToQuickAccess(targetPath);
            }
            else if (File.Exists(targetPath))
            {
                string? dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir))
                    ViewModel.PinToQuickAccess(dir);
            }
        }
    }

    private void ContextMenu_UnpinFromQuickAccess_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null && ExplorerGrid.SelectedItem is ExplorerItem item)
        {
            string targetPath = item.IsVirtual ? (item.ContainerPath ?? "") : item.FullPath;
            ViewModel.UnpinFromQuickAccess(targetPath);
        }
    }

    private void NavigationTreeHeader_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // The group rows (Quick Access, Recent folders, This PC) have nothing to act on: an empty
        // popup there would look broken.
        if (sender is FrameworkElement element && element.DataContext is NavigationNode node &&
            !node.CanPinToQuickAccess && !node.IsQuickAccessItem && !node.IsRecentItem)
        {
            e.Handled = true;
        }
    }

    private static NavigationNode? ResolveContextNode(object sender)
    {
        if (sender is not MenuItem item) return null;
        if (item.DataContext is NavigationNode direct) return direct;

        // Fallback in case the explicit DataContext binding on the ContextMenu has not been applied.
        return item.Parent is ContextMenu menu && menu.PlacementTarget is FrameworkElement target
            ? target.DataContext as NavigationNode
            : null;
    }

    private void ContextMenu_TreePinToQuickAccess_Click(object sender, RoutedEventArgs e)
    {
        if (ResolveContextNode(sender) is NavigationNode node)
        {
            ViewModel?.PinToQuickAccess(node.Location.DiskPath);
        }
    }

    private void ContextMenu_TreeUnpinFromQuickAccess_Click(object sender, RoutedEventArgs e)
    {
        if (ResolveContextNode(sender) is NavigationNode node)
        {
            ViewModel?.UnpinFromQuickAccess(node);
        }
    }

    private void ContextMenu_TreeRemoveFromRecent_Click(object sender, RoutedEventArgs e)
    {
        if (ResolveContextNode(sender) is NavigationNode node)
        {
            ViewModel?.RemoveFromRecentFolders(node);
        }
    }

    private void NavigationTree_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && NavigationTree.SelectedItem is NavigationNode node && node.IsQuickAccessItem)
        {
            ViewModel?.UnpinFromQuickAccess(node);
            e.Handled = true;
        }
    }

    private void ContextMenu_CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (ExplorerGrid.SelectedItem is ExplorerItem item)
        {
            try
            {
                Clipboard.SetText(item.FullPath);
            }
            catch { }
        }
    }

    private void ExplorerGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _typeAhead.Reset();
        _dragStartPoint = e.GetPosition(null);
        _isDragging = false;
        _deferredSingleSelectCandidate = null;

        if (sender is DataGrid grid && e.OriginalSource is DependencyObject source)
        {
            var row = FindVisualParent<DataGridRow>(source);
            if (row != null && row.Item is ExplorerItem clickedItem)
            {
                bool hasModifiers = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
                // If clicking without modifiers on an item that is ALREADY part of a multi-selection,
                // do NOT collapse the selection on mouse down.
                // Defer the single-selection to MouseUp, so if the user starts dragging, the whole selection is dragged!
                if (e.ClickCount == 1 && !hasModifiers && grid.SelectedItems.Contains(clickedItem) && grid.SelectedItems.Count > 1)
                {
                    _deferredSingleSelectCandidate = clickedItem;
                    grid.Focus();
                    e.Handled = true;
                }
            }
        }
    }

    private void ExplorerGrid_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_deferredSingleSelectCandidate != null && !_isDragging)
        {
            var itemToSelect = _deferredSingleSelectCandidate;
            _deferredSingleSelectCandidate = null;

            if (sender is DataGrid grid)
            {
                grid.SelectedItems.Clear();
                grid.SelectedItem = itemToSelect;
                ViewModel?.Explorer.OnSelectionChanged(new List<ExplorerItem> { itemToSelect });
            }
        }
        _deferredSingleSelectCandidate = null;
    }

    private void ExplorerGrid_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _isDragging || ViewModel == null)
            return;

        Point currentPos = e.GetPosition(null);
        Vector diff = _dragStartPoint - currentPos;

        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            _isDragging = true;
            _deferredSingleSelectCandidate = null;
            try
            {
                InitiateDragOut();
            }
            finally
            {
                _isDragging = false;
            }
        }
    }

    private void InitiateDragOut()
    {
        if (ViewModel == null) return;

        bool isInsideArchive = NavigationLocation.IsArchiveFilePath(ViewModel.Explorer.CurrentLocation.DiskPath);

        var selectedItems = ExplorerGrid.SelectedItems.Cast<ExplorerItem>().ToList();
        if (selectedItems.Count == 0 && ViewModel.Explorer.SelectedItems.Count > 0)
        {
            selectedItems = ViewModel.Explorer.SelectedItems.ToList();
        }
        if (selectedItems.Count == 0 && ExplorerGrid.SelectedItem is ExplorerItem single)
        {
            selectedItems.Add(single);
        }

        if (selectedItems.Count == 0) return;

        if (isInsideArchive)
        {
            string archivePath = ViewModel.Explorer.CurrentLocation.DiskPath;
            if (!File.Exists(archivePath)) return;

            var relativePaths = selectedItems
                .Select(i => i.VirtualPath)
                .Where(p => !string.IsNullOrEmpty(p))
                .ToList();

            if (relativePaths.Count == 0) return;

            string sessionDir = DragDropStagingService.CreateSessionFolder();
            List<string> stagedPaths;

            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                stagedPaths = Task.Run(() => DragDropStagingService.StageInternalEntriesAsync(archivePath, relativePaths, sessionDir)).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                ViewModel.StatusText = $"Drag-out extraction error: {ex.Message}";
                return;
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }

            if (stagedPaths.Count > 0)
            {
                var data = new DataObject(DataFormats.FileDrop, stagedPaths.ToArray());
                DragDrop.DoDragDrop(ExplorerGrid, data, DragDropEffects.Copy);
            }
        }
        else
        {
            // Disk files/folders drag: pass existing filesystem paths
            var paths = selectedItems
                .Select(i => i.FullPath)
                .Where(p => File.Exists(p) || Directory.Exists(p))
                .ToArray();

            if (paths.Length > 0)
            {
                var data = new DataObject(DataFormats.FileDrop, paths);
                DragDrop.DoDragDrop(ExplorerGrid, data, DragDropEffects.Copy);
            }
        }
    }

    private void ExplorerBorder_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void ExplorerBorder_Drop(object sender, DragEventArgs e)
    {
        if (ViewModel == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            if (files.Length == 1)
            {
                string target = files[0];
                if (Directory.Exists(target))
                {
                    ViewModel.Explorer.Navigate(new NavigationLocation { DiskPath = target });
                }
                else if (NavigationLocation.IsArchiveFilePath(target))
                {
                    ViewModel.Explorer.Navigate(new NavigationLocation { DiskPath = target, VirtualSubPath = string.Empty });
                }
                else if (File.Exists(target))
                {
                    string? dir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        ViewModel.Explorer.Navigate(new NavigationLocation { DiskPath = dir });
                    }
                }
            }
            else
            {
                // Multiple dropped files: check if they are archives
                var droppedArchives = files.Where(NavigationLocation.IsArchiveFilePath).ToList();
                if (droppedArchives.Count > 0)
                {
                    // Open extraction dialog for the dropped archives
                    var dialog = new ExtractArchivesDialog(droppedArchives);
                    dialog.Owner = Application.Current?.MainWindow;
                    if (dialog.ShowDialog() == true && dialog.FinalArchiveList.Count > 0)
                    {
                        var archives = dialog.FinalArchiveList;
                        var options = dialog.Options;
                        string title = archives.Count == 1
                            ? $"Extract {Path.GetFileName(archives[0])}"
                            : $"Extract {archives.Count} dropped archives";

                        var task = new KLT.Application.Tasks.UserTask(
                            title,
                            "Extraction",
                            $"{archives.Count} dropped archive(s)",
                            options.DestinationFolder,
                            async (prog, ct) =>
                            {
                                var service = new ExtractionService();
                                foreach (var arch in archives)
                                {
                                    ct.ThrowIfCancellationRequested();
                                    await service.ExtractArchiveAsync(arch, options, prog, ct);
                                }
                            });

                        KLT.Application.Tasks.TaskQueue.Default.Enqueue(task);
                        ViewModel.StatusText = $"Enqueued extraction task for dropped archives: {title}";
                    }
                }
                else
                {
                    // Navigate to common parent if directory
                    string? parent = Path.GetDirectoryName(files[0]);
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    {
                        ViewModel.Explorer.Navigate(new NavigationLocation { DiskPath = parent });
                    }
                }
            }
        }
    }
}
