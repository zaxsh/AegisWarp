using AegisWarp.Client.Core;
using Microsoft.UI.Xaml.Controls;

namespace AegisWarp.Client.Views;

public sealed partial class DiagnosticsPage : Page
{
    public DiagnosticsViewModel ViewModel { get; }

    public DiagnosticsPage()
    {
        ViewModel = App.GetService<DiagnosticsViewModel>();
        InitializeComponent();
    }
}
