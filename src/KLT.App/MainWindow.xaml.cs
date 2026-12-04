namespace KLT.App;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using KLT.App.ViewModels;

public partial class MainWindow : Window
{
    private MainViewModel ViewModel => (MainViewModel)DataContext;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.InitializeAsync();
    }

    /// <summary>
    /// The window-level KeyBindings must stay out of the way while the caret is in a text field:
    /// Ctrl+1..5 and Ctrl+E otherwise fire while the user is editing a path or a pattern.
    /// </summary>
    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (!IsTextEditingSource(e.OriginalSource)) return;

        switch (e.Key)
        {
            case Key.D1:
            case Key.D2:
            case Key.D3:
            case Key.D4:
            case Key.D5:
            case Key.NumPad1:
            case Key.NumPad2:
            case Key.NumPad3:
            case Key.NumPad4:
            case Key.NumPad5:
            case Key.E:
            case Key.I:
                e.Handled = true;
                break;
        }
    }

    private static bool IsTextEditingSource(object? source)
    {
        var element = source as DependencyObject;
        while (element != null)
        {
            if (element is TextBoxBase || element is PasswordBox)
            {
                return true;
            }

            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }

        return false;
    }
}
