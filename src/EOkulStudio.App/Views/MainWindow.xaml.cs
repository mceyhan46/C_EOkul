using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using EOkulStudio.Core.Cropping;
using EOkulStudio.Core.Settings;
using EOkulStudio.Desktop.Services;
using EOkulStudio.Desktop.ViewModels;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace EOkulStudio.Desktop.Views;

/// <summary>Tek pencere: ekran değişimi görünüm modelinde, klavye kısayolları ve pencere konumu burada.</summary>
public partial class MainWindow : FluentWindow
{
    private ShellViewModel? _shell;
    private SettingsHolder? _settings;

    public MainWindow()
    {
        InitializeComponent();
        PreviewKeyDown += OnShortcut;
    }

    public void Attach(ShellViewModel shell, SettingsHolder settings)
    {
        _shell = shell;
        _settings = settings;
        DataContext = shell;
        RestorePlacement(settings.Current.Window);
        SystemThemeWatcher.Watch(this, WindowBackdropType.None, true);
    }

    private void RestorePlacement(WindowPlacement? saved)
    {
        var screen = new RectD(
            SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (WindowRules.Fit(saved, screen, MinWidth, MinHeight) is { } placement)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = placement.Left;
            Top = placement.Top;
            Width = placement.Width;
            Height = placement.Height;
            if (placement.Maximized) WindowState = WindowState.Maximized;
            return;
        }

        // Küçük ekranda veya büyük ölçeklemede pencere ekrana sığdırılır.
        var area = SystemParameters.WorkArea;
        Width = Math.Max(MinWidth, Math.Min(Width, area.Width));
        Height = Math.Max(MinHeight, Math.Min(Height, area.Height));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;

        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (!bounds.IsEmpty)
        {
            var placement = new WindowPlacement(
                bounds.Left, bounds.Top, bounds.Width, bounds.Height, WindowState == WindowState.Maximized);
            _settings?.Update(s => s with { Window = placement });
        }
        _shell?.Close();
    }

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if (_shell is null || e.Handled) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        // Odaktaki düğme veya kutu Enter ve boşluk tuşunu kendisi kullanır.
        var onControl = Keyboard.FocusedElement is ButtonBase;

        e.Handled = _shell.Screen switch
        {
            StartViewModel start => modifiers == ModifierKeys.Control && key == Key.O && Run(start.PickFolderCommand),
            ProcessingViewModel processing => key switch
            {
                Key.Escape => Run(processing.CancelCommand),
                Key.Enter when !onControl && processing.IsWaiting => Run(processing.StartCommand),
                _ => false,
            },
            ResultsViewModel results => OnResultsKey(results, key, modifiers, onControl),
            EditorViewModel editor => OnEditorKey(editor, key, modifiers, onControl),
            SettingsViewModel settings => key == Key.Escape && Run(settings.CancelCommand),
            _ => false,
        };
    }

    private bool OnResultsKey(ResultsViewModel results, Key key, ModifierKeys modifiers, bool onControl)
    {
        if (modifiers == ModifierKeys.Control && key == Key.O)
        {
            if (Run(results.NewCommand) && _shell?.Screen is StartViewModel start) Run(start.PickFolderCommand);
            return true;
        }
        if (modifiers != ModifierKeys.None) return false;

        switch (key)
        {
            case Key.Left:
                results.Step(-1);
                return true;
            case Key.Right:
                results.Step(1);
                return true;
            case Key.Up:
                results.Step(-ResultsViewModel.Columns);
                return true;
            case Key.Down:
                results.Step(ResultsViewModel.Columns);
                return true;
            case Key.Enter when !onControl:
                Run(results.ApproveCommand);
                return true;
            case Key.E:
                return Run(results.EditCommand);
            case Key.Escape:
                return Run(results.NewCommand);
            default:
                return false;
        }
    }

    private static bool OnEditorKey(EditorViewModel editor, Key key, ModifierKeys modifiers, bool onControl)
    {
        if (modifiers == ModifierKeys.Control)
        {
            if (key is not (Key.Left or Key.Right)) return false;
            editor.RotateBy(key == Key.Left ? -1 : 1);
            return true;
        }

        var large = modifiers == ModifierKeys.Shift;
        switch (key)
        {
            case Key.Left:
                editor.Nudge(-1, 0, large);
                return true;
            case Key.Right:
                editor.Nudge(1, 0, large);
                return true;
            case Key.Up:
                editor.Nudge(0, -1, large);
                return true;
            case Key.Down:
                editor.Nudge(0, 1, large);
                return true;
            case Key.Add or Key.OemPlus:
                editor.ZoomBy(1);
                return true;
            case Key.Subtract or Key.OemMinus:
                editor.ZoomBy(-1);
                return true;
            case Key.Enter when !onControl:
                Run(editor.SaveCommand);
                return true;
            case Key.Escape:
                return Run(editor.CancelCommand);
            case >= Key.D1 and <= Key.D9 when editor.HasSeveralFaces:
                _ = editor.ChooseFaceAsync(key - Key.D1);
                return true;
            case >= Key.NumPad1 and <= Key.NumPad9 when editor.HasSeveralFaces:
                _ = editor.ChooseFaceAsync(key - Key.NumPad1);
                return true;
            default:
                return false;
        }
    }

    private static bool Run(ICommand command)
    {
        if (!command.CanExecute(null)) return false;
        command.Execute(null);
        return true;
    }
}
