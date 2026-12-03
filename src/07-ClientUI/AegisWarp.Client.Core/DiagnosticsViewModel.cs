using System.Collections.ObjectModel;
using System.Diagnostics;
using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Logging.Contracts;
using AegisWarp.Serialization.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegisWarp.Client.Core;

public sealed partial class DiagnosticsViewModel : ViewModelBase
{
    private readonly IInMemoryLogBuffer _logBuffer;
    private readonly IJsonSerializer _serializer;
    private readonly IProtectionOrchestrator _orchestrator;

    [ObservableProperty]
    private string _lastExportPath = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public ObservableCollection<LogEntry> RecentLogs { get; } = [];

    public DiagnosticsViewModel(
        IInMemoryLogBuffer logBuffer,
        IJsonSerializer serializer,
        IProtectionOrchestrator orchestrator)
    {
        _logBuffer = logBuffer;
        _serializer = serializer;
        _orchestrator = orchestrator;
        RefreshLogs();
    }

    [RelayCommand]
    public void RefreshLogs()
    {
        RecentLogs.Clear();
        foreach (LogEntry entry in _logBuffer.Snapshot().Reverse())
        {
            RecentLogs.Add(entry);
        }
    }

    [RelayCommand]
    public Task ExportRedactedBundleAsync()
        => ExportRedactedBundleToDirectoryAsync(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AegisWarp", "Diagnostics"));

    public async Task<string> ExportRedactedBundleToDirectoryAsync(string directoryPath)
    {
        Directory.CreateDirectory(directoryPath);
        string filePath = Path.Combine(directoryPath, $"aegiswarp-diag-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
        var payload = new
        {
            ExportedAtUtc = DateTime.UtcNow,
            TelemetryEnabled = false,
            PersistentDiskLogging = false,
            Logs = _logBuffer.Snapshot(),
        };

        string json = _serializer.Serialize(payload);
        await File.WriteAllTextAsync(filePath, json);
        LastExportPath = filePath;
        StatusMessage = $"Redacted diagnostics saved locally to {filePath}";
        return filePath;
    }

    [RelayCommand]
    public async Task RestoreInternetAsync()
    {
        try
        {
            await _orchestrator.RestoreNetworkAsync();
            StatusMessage = "Network state restored cleanly.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    public void OpenDiagnosticsFolder()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AegisWarp", "Diagnostics");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }
}

public sealed partial class TrayViewModel : ViewModelBase, IEventMessageReceiver<ProtectionStateChangedMessage>
{
    private readonly IProtectionOrchestrator _orchestrator;
    private readonly IUiDispatcher _dispatcher;

    [ObservableProperty]
    private string _tooltipText = "AegisWarp — Disconnected";

    [ObservableProperty]
    private string _toggleMenuText = "Connect Protection";

    public TrayViewModel(IProtectionOrchestrator orchestrator, IUiDispatcher dispatcher)
    {
        _orchestrator = orchestrator;
        _dispatcher = dispatcher;
    }

    public void Receive(ProtectionStateChangedMessage message)
    {
        _dispatcher.Enqueue(() =>
        {
            TooltipText = $"AegisWarp — {message.Status} ({message.Mode})";
            ToggleMenuText = message.Status is Common.Core.TunnelStatus.Connected or Common.Core.TunnelStatus.Degraded
                ? "Disconnect Protection"
                : "Connect Protection";
        });
    }

    [RelayCommand]
    public async Task QuickToggleAsync()
    {
        try
        {
            if (_orchestrator.CurrentStatus is Common.Core.TunnelStatus.Connected or Common.Core.TunnelStatus.Degraded)
            {
                await _orchestrator.DisconnectAsync();
            }
            else
            {
                await _orchestrator.ConnectAsync();
            }
        }
        catch (Exception)
        {
        }
    }

    [RelayCommand]
    public async Task RestoreNetworkAsync()
    {
        try
        {
            await _orchestrator.RestoreNetworkAsync();
        }
        catch (Exception)
        {
        }
    }
}

public sealed partial class ShellViewModel : ViewModelBase
{
    [ObservableProperty]
    private string _selectedNavTag = "dashboard";

    [ObservableProperty]
    private string _appTitle = "AegisWarp — Zero-Telemetry Hybrid Accelerator";
}
