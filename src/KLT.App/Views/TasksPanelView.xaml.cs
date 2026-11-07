namespace KLT.App.Views;

using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KLT.Application.Tasks;

public partial class TasksPanelView : UserControl
{
    public TasksPanelView()
    {
        InitializeComponent();
    }

    private void DataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        try
        {
            if (sender is DataGrid grid && grid.SelectedItem is UserTask task)
            {
                // Double-click opens the destination folder directly in Windows Explorer
                string dst = task.DestinationDescription;
                if (!string.IsNullOrEmpty(dst))
                {
                    string? folder = Directory.Exists(dst) ? dst : (File.Exists(dst) ? Path.GetDirectoryName(dst) : null);
                    if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "explorer.exe",
                            Arguments = folder,
                            UseShellExecute = true
                        });
                        return;
                    }
                }

                // If destination folder doesn't exist yet, show task status summary
                MessageBox.Show(
                    Window.GetWindow(this),
                    $"Task: {task.Title}\nStatus: {task.Status}\nDuration: {task.FormattedDuration}\nSource: {task.SourceDescription}\nDestination: {task.DestinationDescription}",
                    "Task Details",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }
        catch { /* Never crash on user interaction */ }
    }
}
