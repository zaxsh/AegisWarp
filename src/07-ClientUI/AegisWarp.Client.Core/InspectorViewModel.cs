using System.Collections.ObjectModel;
using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using AegisWarp.Engines.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegisWarp.Client.Core;

public sealed partial class InspectorViewModel : ViewModelBase, IEventMessageReceiver<DomainRoutedMessage>
{
    private readonly IDomainInspectorService _inspectorService;
    private readonly IUiDispatcher _dispatcher;
    private readonly List<DomainRoutingDecision> _allDecisions = [];

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private string _selectedEngineFilter = "All";

    [ObservableProperty]
    private string _manualDomainInput = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private int _directCount;

    [ObservableProperty]
    private int _dpiBypassCount;

    [ObservableProperty]
    private int _anycastCount;

    [ObservableProperty]
    private int _blockedCount;

    public ObservableCollection<DomainRoutingDecision> FilteredDecisions { get; } = [];

    public InspectorViewModel(IDomainInspectorService inspectorService, IUiDispatcher dispatcher)
    {
        _inspectorService = inspectorService;
        _dispatcher = dispatcher;
        ReloadFromService();
    }

    partial void OnSearchQueryChanged(string value) => RebuildFilteredList();
    partial void OnSelectedEngineFilterChanged(string value) => RebuildFilteredList();

    public void Receive(DomainRoutedMessage message)
    {
        _dispatcher.Enqueue(() =>
        {
            _allDecisions.Insert(0, message.Decision);
            if (_allDecisions.Count > 200)
            {
                _allDecisions.RemoveAt(_allDecisions.Count - 1);
            }
            RebuildFilteredList();
        });
    }

    public void ReloadFromService()
    {
        _allDecisions.Clear();
        _allDecisions.AddRange(_inspectorService.RecentDecisions);
        RebuildFilteredList();
    }

    [RelayCommand]
    public void SetFilter(string? filter)
    {
        SelectedEngineFilter = string.IsNullOrWhiteSpace(filter) ? "All" : filter;
    }

    [RelayCommand]
    public Task OverrideToAutoAsync(string? domain) => ApplyOverrideAsync(domain, DomainRouteOverride.Auto);

    [RelayCommand]
    public Task OverrideToDirectAsync(string? domain) => ApplyOverrideAsync(domain, DomainRouteOverride.Direct);

    [RelayCommand]
    public Task OverrideToDpiBypassAsync(string? domain) => ApplyOverrideAsync(domain, DomainRouteOverride.DpiBypass);

    [RelayCommand]
    public Task OverrideToAnycastAsync(string? domain) => ApplyOverrideAsync(domain, DomainRouteOverride.AnycastTunnel);

    [RelayCommand]
    public async Task ReportSiteBlockedVpnAsync(string? domain)
    {
        string target = string.IsNullOrWhiteSpace(domain) ? ManualDomainInput.Trim() : domain.Trim();
        if (string.IsNullOrEmpty(target))
        {
            return;
        }

        try
        {
            await _inspectorService.ReportSiteBlockedVpnAsync(target);
            StatusMessage = $"Rescued '{target}' -> Direct + Local DPI-Bypass.";
            if (string.IsNullOrWhiteSpace(domain))
            {
                ManualDomainInput = string.Empty;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    public async Task ClearCacheAsync()
    {
        try
        {
            await _inspectorService.ClearCacheAsync();
            _allDecisions.Clear();
            RebuildFilteredList();
            StatusMessage = "Cleared domain routing cache.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private async Task ApplyOverrideAsync(string? domain, DomainRouteOverride routeOverride)
    {
        string target = string.IsNullOrWhiteSpace(domain) ? ManualDomainInput.Trim() : domain.Trim();
        if (string.IsNullOrEmpty(target))
        {
            return;
        }

        try
        {
            await _inspectorService.OverrideDomainAsync(target, routeOverride);
            StatusMessage = $"Updated '{target}' -> {routeOverride}.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private void RebuildFilteredList()
    {
        TotalCount = _allDecisions.Count;
        DirectCount = _allDecisions.Count(d => d.Engine == RoutingEngineKind.Direct);
        DpiBypassCount = _allDecisions.Count(d => d.Engine == RoutingEngineKind.DpiBypass);
        AnycastCount = _allDecisions.Count(d => d.Engine == RoutingEngineKind.AnycastTunnel);
        BlockedCount = _allDecisions.Count(d => d.Engine == RoutingEngineKind.BlockedByNetShield);

        FilteredDecisions.Clear();
        string query = SearchQuery.Trim();
        IEnumerable<DomainRoutingDecision> items = _allDecisions;

        if (!string.Equals(SelectedEngineFilter, "All", StringComparison.OrdinalIgnoreCase))
        {
            items = items.Where(d => string.Equals(d.Engine.ToString(), SelectedEngineFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(query))
        {
            items = items.Where(d => d.Domain.Contains(query, StringComparison.OrdinalIgnoreCase)
                                     || d.Reason.Contains(query, StringComparison.OrdinalIgnoreCase)
                                     || d.Engine.ToString().Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        foreach (DomainRoutingDecision item in items)
        {
            FilteredDecisions.Add(item);
        }
    }
}
