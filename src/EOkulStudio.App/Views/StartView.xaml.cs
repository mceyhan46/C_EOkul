using System.Windows;
using System.Windows.Controls;
using EOkulStudio.Desktop.ViewModels;

namespace EOkulStudio.Desktop.Views;

public partial class StartView : UserControl
{
    public StartView()
    {
        InitializeComponent();
        DragOver += OnDragOver;
        Drop += OnDrop;
    }

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DataContext is StartViewModel start && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths)
            await start.DropAsync(paths);
    }
}
