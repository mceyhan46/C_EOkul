using System.Windows.Controls;

namespace EOkulStudio.Desktop.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        Loaded += (_, _) => Focus();
    }
}
