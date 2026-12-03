using System.Windows.Input;
using AegisWarp.Client.Core;
using AegisWarp.Client.Views;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using WinUIEx;

namespace AegisWarp.Client;

public sealed partial class MainWindow : Window
{
    private bool _allowCloseExit;

    public DashboardViewModel DashboardViewModel { get; }
    public TrayViewModel TrayViewModel { get; }
    public ShellViewModel ShellViewModel { get; }
    public ICommand TrayOpenCommand { get; }

    public MainWindow(
        DashboardViewModel dashboardViewModel,
        TrayViewModel trayViewModel,
        ShellViewModel shellViewModel)
    {
        DashboardViewModel = dashboardViewModel;
        TrayViewModel = trayViewModel;
        ShellViewModel = shellViewModel;
        TrayOpenCommand = new RelayCommand(RestoreAndActivate);

        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        this.SetWindowSize(1020, 660);
        var manager = WindowManager.Get(this);
        manager.MinWidth = 860;
        manager.MinHeight = 600;

        try
        {
            SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
        }
        catch (Exception)
        {
        }

        string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "aegiswarp.ico");
        if (File.Exists(icoPath))
        {
            AppWindow.SetIcon(icoPath);
            TrayIcon.IconSource = new BitmapImage(new Uri(icoPath));
        }

        string pngPath = Path.Combine(AppContext.BaseDirectory, "Assets", "aegiswarp-logo.png");
        if (File.Exists(pngPath))
        {
            TitleBarLogo.Source = new BitmapImage(new Uri(pngPath));
        }

        Activated += OnFirstActivated;
        Closed += OnWindowClosed;

        NavView.SelectedItem = NavView.MenuItems[0];
        ContentFrame.Navigate(typeof(DashboardPage));
    }

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= OnFirstActivated;
        try
        {
            TrayIcon.ForceCreate();
        }
        catch (Exception)
        {
            // Tray icon creation can fail in headless/non-interactive sessions; keep window functional.
        }
    }

    public void RestoreAndActivate()
    {
        AppWindow.Show();
        Activate();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        if (_allowCloseExit)
        {
            return;
        }

        args.Handled = true;
        AppWindow.Hide();
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            ShellViewModel.SelectedNavTag = tag;
            Type target = tag switch
            {
                "inspector" => typeof(InspectorPage),
                "profiles" => typeof(ProfilesPage),
                "settings" => typeof(SettingsPage),
                "diagnostics" => typeof(DiagnosticsPage),
                _ => typeof(DashboardPage),
            };
            if (ContentFrame.CurrentSourcePageType != target)
            {
                ContentFrame.Navigate(target);
            }
        }
    }

    private void OnTrayOpenClick(object sender, RoutedEventArgs e)
        => RestoreAndActivate();

    private async void OnTrayExitClick(object sender, RoutedEventArgs e)
    {
        _allowCloseExit = true;
        TrayIcon.Dispose();
        await ((App)Application.Current).ShutdownApplicationAsync();
    }
}
