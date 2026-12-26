namespace KLT.App.ViewModels;

using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using KLT.Application.Explorer;

public partial class NavigationNode : ObservableObject
{
    /// <summary>
    /// Observable so a language change can retitle the group nodes in place, without rebuilding
    /// the tree and losing what the user had expanded.
    /// </summary>
    [ObservableProperty]
    private string _title = string.Empty;

    public NavigationLocation Location { get; init; } = new();
    public string IconKey { get; set; } = "IconFolder";

    public bool IsQuickAccessGroup { get; init; }
    public bool IsQuickAccessItem { get; init; }

    /// <summary>Header of the recent-folders group: selecting it must not navigate anywhere.</summary>
    public bool IsRecentGroup { get; init; }

    /// <summary>
    /// A flat entry of the recent-folders group: a shortcut, not a branch. Its context menu can
    /// therefore remove it from the list.
    /// </summary>
    public bool IsRecentItem { get; init; }

    public bool IsExpandableDirectory { get; init; }

    /// <summary>True for a real folder that is neither a group nor already pinned.</summary>
    public bool CanPinToQuickAccess =>
        !IsQuickAccessGroup && !IsQuickAccessItem && !string.IsNullOrEmpty(Location.DiskPath);

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isSelected;

    private bool _isLoaded;

    public ObservableCollection<NavigationNode> Children { get; } = new();

    public NavigationNode() { }

    public NavigationNode(string title, NavigationLocation location, string iconKey = "IconFolder", bool isExpandable = false)
    {
        Title = title;
        Location = location;
        IconKey = iconKey;
        IsExpandableDirectory = isExpandable;

        if (isExpandable)
        {
            Children.Add(new NavigationNode("Loading...", new NavigationLocation(), "IconFolder"));
        }
    }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && !_isLoaded && IsExpandableDirectory)
        {
            _ = LoadChildrenAsync();
        }
    }

    public async Task LoadChildrenAsync()
    {
        if (_isLoaded) return;
        _isLoaded = true;

        string path = Location.DiskPath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            UpdateChildrenOnUI(new List<NavigationNode>());
            return;
        }

        try
        {
            var nodes = await Task.Run(() =>
            {
                var result = new List<NavigationNode>();
                try
                {
                    var dirInfo = new DirectoryInfo(path);
                    var dirs = dirInfo.GetDirectories();
                    foreach (var subDir in dirs.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        try
                        {
                            if ((subDir.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                                continue;

                            result.Add(new NavigationNode(
                                subDir.Name,
                                new NavigationLocation { DiskPath = subDir.FullName, VirtualSubPath = string.Empty },
                                "IconFolder",
                                isExpandable: true
                            ));
                        }
                        catch { }
                    }
                }
                catch { }
                return result;
            });

            UpdateChildrenOnUI(nodes);
        }
        catch
        {
            UpdateChildrenOnUI(new List<NavigationNode>());
        }
    }

    private void UpdateChildrenOnUI(List<NavigationNode> newNodes)
    {
        var app = System.Windows.Application.Current;
        if (app != null && !app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.Invoke(() => ApplyChildren(newNodes));
        }
        else
        {
            ApplyChildren(newNodes);
        }
    }

    private void ApplyChildren(List<NavigationNode> newNodes)
    {
        Children.Clear();
        foreach (var node in newNodes)
        {
            Children.Add(node);
        }
    }
}
