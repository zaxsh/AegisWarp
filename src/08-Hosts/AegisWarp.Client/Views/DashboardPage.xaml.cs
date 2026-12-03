using System.ComponentModel;
using AegisWarp.Client.Core;
using AegisWarp.Common.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace AegisWarp.Client.Views;

public sealed partial class DashboardPage : Page
{
    private readonly Line _guideLineTop = new()
    {
        Stroke = new SolidColorBrush(Color.FromArgb(255, 34, 39, 49)),
        StrokeThickness = 1,
    };

    private readonly Line _guideLineMid = new()
    {
        Stroke = new SolidColorBrush(Color.FromArgb(255, 34, 39, 49)),
        StrokeThickness = 1,
    };

    private readonly Polygon _downArea = new()
    {
        Fill = new SolidColorBrush(Color.FromArgb(34, 16, 185, 129)),
    };

    private readonly Polyline _downLine = new()
    {
        Stroke = new SolidColorBrush(Color.FromArgb(255, 16, 185, 129)),
        StrokeThickness = 2.0,
    };

    private readonly Polyline _upLine = new()
    {
        Stroke = new SolidColorBrush(Color.FromArgb(190, 148, 163, 184)),
        StrokeThickness = 1.5,
    };

    public DashboardViewModel ViewModel { get; }

    public DashboardPage()
    {
        ViewModel = App.GetService<DashboardViewModel>();
        InitializeComponent();

        string pngPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "aegiswarp-logo.png");
        if (File.Exists(pngPath))
        {
            HeroLogoImage.Source = new BitmapImage(new Uri(pngPath));
        }

        ThroughputCanvas.Children.Add(_guideLineTop);
        ThroughputCanvas.Children.Add(_guideLineMid);
        ThroughputCanvas.Children.Add(_downArea);
        ThroughputCanvas.Children.Add(_upLine);
        ThroughputCanvas.Children.Add(_downLine);

        Loaded += (_, _) =>
        {
            ViewModel.SparklineUpdated -= OnSparklineUpdated;
            ViewModel.SparklineUpdated += OnSparklineUpdated;
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            UpdateVisualState();
            RedrawSparkline();
        };
        Unloaded += (_, _) =>
        {
            ViewModel.SparklineUpdated -= OnSparklineUpdated;
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        };
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DashboardViewModel.Mode) or nameof(DashboardViewModel.IsConnected) or nameof(DashboardViewModel.Status))
        {
            UpdateVisualState();
        }
    }

    private void UpdateVisualState()
    {
        var activeBg = (Brush)Application.Current.Resources["AegisCardAltBrush"];
        var activeFg = (Brush)Application.Current.Resources["AegisPrimaryTextBrush"];
        var inactiveBg = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        var inactiveFg = (Brush)Application.Current.Resources["AegisMutedTextBrush"];

        SetSegmentStyle(SmartModeBtn, ViewModel.Mode == OperatingMode.SmartHybrid, activeBg, activeFg, inactiveBg, inactiveFg);
        SetSegmentStyle(AccelModeBtn, ViewModel.Mode == OperatingMode.ZeroVpnIpAccelerator, activeBg, activeFg, inactiveBg, inactiveFg);
        SetSegmentStyle(FullModeBtn, ViewModel.Mode == OperatingMode.FullAnycastPrivacy, activeBg, activeFg, inactiveBg, inactiveFg);

        if (ViewModel.IsConnected)
        {
            HeroStatusText.Foreground = (Brush)Application.Current.Resources["AegisEmeraldBrush"];
            HeroLogoRing.Background = (Brush)Application.Current.Resources["AegisEmeraldSoftBrush"];
            HeroLogoRing.BorderBrush = (Brush)Application.Current.Resources["AegisEmeraldBrush"];
        }
        else
        {
            HeroStatusText.Foreground = (Brush)Application.Current.Resources["AegisPrimaryTextBrush"];
            HeroLogoRing.Background = (Brush)Application.Current.Resources["AegisCardAltBrush"];
            HeroLogoRing.BorderBrush = (Brush)Application.Current.Resources["AegisCardBorderBrush"];
        }
    }

    private static void SetSegmentStyle(Button button, bool isActive, Brush activeBg, Brush activeFg, Brush inactiveBg, Brush inactiveFg)
    {
        button.Background = isActive ? activeBg : inactiveBg;
        button.Foreground = isActive ? activeFg : inactiveFg;
    }

    private void OnSparklineUpdated(object? sender, EventArgs e) => RedrawSparkline();

    private void OnThroughputCanvasSizeChanged(object sender, SizeChangedEventArgs e) => RedrawSparkline();

    private void RedrawSparkline()
    {
        double width = ThroughputCanvas.ActualWidth;
        double height = ThroughputCanvas.ActualHeight;
        if (width <= 4 || height <= 4)
        {
            return;
        }

        _guideLineTop.X1 = 0;
        _guideLineTop.X2 = width;
        _guideLineTop.Y1 = height * 0.25;
        _guideLineTop.Y2 = height * 0.25;

        _guideLineMid.X1 = 0;
        _guideLineMid.X2 = width;
        _guideLineMid.Y1 = height * 0.60;
        _guideLineMid.Y2 = height * 0.60;

        ReadOnlySpan<double> down = ViewModel.DownloadHistoryKbps;
        ReadOnlySpan<double> up = ViewModel.UploadHistoryKbps;

        double maxVal = 16.0;
        for (int i = 0; i < down.Length; i++)
        {
            if (down[i] > maxVal) maxVal = down[i];
            if (up[i] > maxVal) maxVal = up[i];
        }

        var downAreaPoints = new PointCollection();
        var downLinePoints = new PointCollection();
        var upLinePoints = new PointCollection();

        double stepX = width / Math.Max(1, down.Length - 1);
        downAreaPoints.Add(new Point(0, height - 4));
        for (int i = 0; i < down.Length; i++)
        {
            double x = i * stepX;
            double dVal = double.IsFinite(down[i]) ? Math.Max(0.0, down[i]) : 0.0;
            double uVal = double.IsFinite(up[i]) ? Math.Max(0.0, up[i]) : 0.0;
            double yDown = Math.Clamp(height - 4 - ((dVal / maxVal) * (height - 8)), 4.0, height - 4.0);
            double yUp = Math.Clamp(height - 4 - ((uVal / maxVal) * (height - 8)), 4.0, height - 4.0);
            downAreaPoints.Add(new Point(x, yDown));
            downLinePoints.Add(new Point(x, yDown));
            upLinePoints.Add(new Point(x, yUp));
        }
        downAreaPoints.Add(new Point(width, height - 4));

        _downArea.Points = downAreaPoints;
        _downLine.Points = downLinePoints;
        _upLine.Points = upLinePoints;
    }
}
