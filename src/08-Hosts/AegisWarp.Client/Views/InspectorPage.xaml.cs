using AegisWarp.Client.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AegisWarp.Client.Views;

public sealed partial class InspectorPage : Page
{
    public InspectorViewModel ViewModel { get; }

    public InspectorPage()
    {
        ViewModel = App.GetService<InspectorViewModel>();
        InitializeComponent();
    }

    private void OnPinDirectClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string domain })
            ViewModel.OverrideToDirectCommand.Execute(domain);
    }

    private void OnPinDpiClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string domain })
            ViewModel.OverrideToDpiBypassCommand.Execute(domain);
    }

    private void OnPinAnycastClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string domain })
            ViewModel.OverrideToAnycastCommand.Execute(domain);
    }

    private void OnResetAutoClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string domain })
            ViewModel.OverrideToAutoCommand.Execute(domain);
    }
}
