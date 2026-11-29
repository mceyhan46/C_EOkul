using System.Windows.Controls;
using System.Windows.Threading;

namespace EOkulStudio.Desktop.Views;

public partial class EditorView : UserControl
{
    public EditorView()
    {
        InitializeComponent();
        Loaded += (_, _) => Focus();
        // Fareyle tıklanan düğmede odak kalmaz; Enter yine "Kaydet ve Sonraki" olur.
        PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { Focus(); });
    }
}
