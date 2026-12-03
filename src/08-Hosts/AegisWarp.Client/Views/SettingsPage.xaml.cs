using AegisWarp.Client.Core;
using AegisWarp.OperatingSystems.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AegisWarp.Client.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel { get; }

    public SettingsPage()
    {
        ViewModel = App.GetService<SettingsViewModel>();
        InitializeComponent();
    }

    private void OnAddDiscoveredAppClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: DiscoveredApplication app })
            ViewModel.AddDiscoveredAppToSplitTunnelCommand.Execute(app);
    }
}
