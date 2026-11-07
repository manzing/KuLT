namespace KLT.App.Views;

using System.IO;
using System.Windows;
using System.Windows.Controls;
using KLT.App.ViewModels;

public partial class ConvertStudioView : UserControl
{
    private ConvertStudioViewModel? ViewModel => DataContext as ConvertStudioViewModel;

    public ConvertStudioView()
    {
        InitializeComponent();
    }

    private void ConvertPaths_DragOver(object sender, DragEventArgs e)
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

    private void ConvertPaths_Drop(object sender, DragEventArgs e)
    {
        if (ViewModel == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            string dropped = files[0];
            string path = Directory.Exists(dropped) ? dropped : (Path.GetDirectoryName(dropped) ?? dropped);

            if (string.IsNullOrWhiteSpace(ViewModel.SourcePath))
            {
                ViewModel.SourcePath = path;
            }
            else
            {
                ViewModel.DestinationPath = path;
            }
        }
    }
}
