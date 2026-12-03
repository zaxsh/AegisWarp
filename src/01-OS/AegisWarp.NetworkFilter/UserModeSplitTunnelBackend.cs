using AegisWarp.Common.Core;
using AegisWarp.Logging.Contracts;

namespace AegisWarp.NetworkFilter;

public sealed class UserModeSplitTunnelBackend(
    IWfpNativeClient nativeClient,
    IAegisLogger logger) : ISplitTunnelBackend, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private nint _sessionHandle;
    private bool _disposed;

    public string BackendName => "User-Mode WFP + Route Split Tunnel";
    public bool RequiresKernelDriver => false;

    public async Task ApplyAsync(SplitTunnelPolicy policy, string? tunnelInterfaceId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ct.ThrowIfCancellationRequested();

        if (policy.Mode == SplitTunnelMode.Disabled)
        {
            await ClearAsync(ct);
            return;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_sessionHandle == nint.Zero)
            {
                ThrowIfFailed(nativeClient.CreateSession(dynamicSession: true, out _sessionHandle), "CreateSession");
            }

            bool inTx = false;
            try
            {
                ThrowIfFailed(nativeClient.BeginTransaction(_sessionHandle), "BeginTransaction");
                inTx = true;

                Guid providerId = WfpProviderIdentifiers.SplitTunnelProviderId;
                Guid sublayerId = WfpProviderIdentifiers.SplitTunnelSublayerId;

                ThrowIfFailed(nativeClient.CreateProvider(_sessionHandle, providerId, "AegisWarp Split Tunnel", BackendName, persistent: false), "CreateProvider");
                ThrowIfFailed(nativeClient.CreateSublayer(_sessionHandle, providerId, sublayerId, "AegisWarp Split Tunnel", WfpProviderIdentifiers.SplitTunnelSublayerWeight, persistent: false), "CreateSublayer");
                ThrowIfFailed(nativeClient.DestroySublayerFilters(_sessionHandle, providerId, sublayerId), "DestroySublayerFilters");

                if (policy.Mode == SplitTunnelMode.Exclude)
                {
                    ApplyRules(_sessionHandle, providerId, sublayerId, policy, WfpAction.Permit, weight: 12);
                }
                else if (policy.Mode == SplitTunnelMode.Include)
                {
                    ThrowIfFailed(nativeClient.PermitLoopback(_sessionHandle, providerId, sublayerId, WfpLayer.AppAuthConnectV4, 15, persistent: false, out _), "PermitLoopbackV4");
                    if (ulong.TryParse(tunnelInterfaceId, out ulong luid) && luid > 0)
                    {
                        ThrowIfFailed(nativeClient.PermitNetworkInterface(_sessionHandle, providerId, sublayerId, WfpLayer.AppAuthConnectV4, luid, 14, persistent: false, out _), "PermitTunnelIf");
                    }

                    ApplyRules(_sessionHandle, providerId, sublayerId, policy, WfpAction.Permit, weight: 12);
                    ThrowIfFailed(nativeClient.BlockLayer(_sessionHandle, providerId, sublayerId, WfpLayer.AppAuthConnectV4, 1, persistent: false, out _), "IncludeBlockNonListed");
                }

                ThrowIfFailed(nativeClient.CommitTransaction(_sessionHandle), "CommitTransaction");
                inTx = false;
                logger.Info("SplitTunnel", $"Applied {policy.Mode} policy (Apps={policy.ApplicationPaths.Count}, IPs={policy.IpOrCidrs.Count}, Domains={policy.Domains.Count}).");
            }
            catch
            {
                if (inTx)
                {
                    nativeClient.AbortTransaction(_sessionHandle);
                }
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await _gate.WaitAsync(ct);
        try
        {
            if (_sessionHandle != nint.Zero)
            {
                nativeClient.DestroyProvider(_sessionHandle, WfpProviderIdentifiers.SplitTunnelProviderId, WfpProviderIdentifiers.SplitTunnelSublayerId);
                nativeClient.DestroySession(_sessionHandle);
                _sessionHandle = nint.Zero;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        if (_sessionHandle != nint.Zero)
        {
            nativeClient.DestroySession(_sessionHandle);
            _sessionHandle = nint.Zero;
        }
        _gate.Dispose();
    }

    private void ApplyRules(nint session, Guid providerId, Guid sublayerId, SplitTunnelPolicy policy, WfpAction action, ulong weight)
    {
        foreach (string appPath in policy.ApplicationPaths.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            ThrowIfFailed(nativeClient.AddAppRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV4, appPath.Trim(), action, weight, persistent: false, out _), "AddAppRule");
        }

        foreach (string cidr in policy.IpOrCidrs.Where(c => !string.IsNullOrWhiteSpace(c)))
        {
            if (WfpFirewallEngine.TryParseIpv4Cidr(cidr, out uint addr, out uint mask))
            {
                ThrowIfFailed(nativeClient.AddIpv4CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV4, addr, mask, 0, -1, action, weight, persistent: false, out _), "AddCidrRule");
            }
        }
    }

    private static void ThrowIfFailed(uint status, string operation)
    {
        if (status != 0)
        {
            throw new InvalidOperationException($"Split-tunnel operation '{operation}' failed with status 0x{status:X8}.");
        }
    }
}
