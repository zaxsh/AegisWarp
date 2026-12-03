using AegisWarp.Client.Core;
using AegisWarp.Configurations.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AegisWarp.Client.Views;

public sealed partial class ProfilesPage : Page
{
    public ProfilesViewModel ViewModel { get; }

    public ProfilesPage()
    {
        ViewModel = App.GetService<ProfilesViewModel>();
        InitializeComponent();
    }

    private void OnApplyProfileClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ConnectionProfile profile })
            ViewModel.ApplyProfileCommand.Execute(profile);
    }

    private void OnDeleteProfileClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ConnectionProfile profile })
            ViewModel.DeleteCustomProfileCommand.Execute(profile);
    }
}
