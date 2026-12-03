using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using EOkulStudio.Desktop.ViewModels;

namespace EOkulStudio.Desktop.Views;

public partial class ResultsView : UserControl
{
    private ResultsViewModel? _results;

    public ResultsView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Watch(DataContext as ResultsViewModel);
            ShowSelected();
            Focus();
        };
        Unloaded += (_, _) => Watch(null);
        DataContextChanged += (_, e) =>
        {
            if (IsLoaded) Watch(e.NewValue as ResultsViewModel);
        };
        // Fareyle tıklanan düğmede odak kalmaz; Enter yine "Onayla" olur.
        PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { Focus(); });
    }

    private void Watch(ResultsViewModel? results)
    {
        if (_results is not null) _results.PropertyChanged -= OnChanged;
        _results = results;
        if (_results is not null) _results.PropertyChanged += OnChanged;
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ResultsViewModel.SelectedRowIndex)) ShowSelected();
    }

    private void ShowSelected() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (_results is { } results && results.SelectedRowIndex >= 0 && results.SelectedRowIndex < results.Rows.Count)
            Rows.ScrollIntoView(results.Rows[results.SelectedRowIndex]);
    });
}
