using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Crypto.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.Logging.Contracts;

namespace AegisWarp.Engines.Tunnel;

public sealed class TunnelOrchestrator : ITunnelOrchestrator
{
    private static readonly TransportProtocol[] DefaultFallbackChain =
    [
        TransportProtocol.WireGuardUdp,
        TransportProtocol.ObfuscatedUdp,
        TransportProtocol.MasqueHttp3,
        TransportProtocol.StealthTls,
    ];

    private readonly IKeyPairGenerator _keyGenerator;
    private readonly IAnycastProvisioner _provisioner;
    private readonly IAnycastEndpointProber _prober;
    private readonly PathMtuDiscoverer _mtuDiscoverer;
    private readonly IAegisConfiguration _config;
    private readonly IReadOnlyDictionary<TransportProtocol, ITunnelTransport> _transports;
    private readonly IAegisLogger _logger;

    private ITunnelTransport? _activeTransport;

    public TunnelOrchestrator(
        IKeyPairGenerator keyGenerator,
        IAnycastProvisioner provisioner,
        IAnycastEndpointProber prober,
        PathMtuDiscoverer mtuDiscoverer,
        IAegisConfiguration config,
        IEnumerable<ITunnelTransport> transports,
        IAegisLogger logger)
    {
        _keyGenerator = keyGenerator;
        _provisioner = provisioner;
        _prober = prober;
        _mtuDiscoverer = mtuDiscoverer;
        _config = config;
        _transports = transports.ToDictionary(t => t.Protocol);
        _logger = logger;
    }

    public int LastNegotiatedMtu { get; private set; }
    public TransportProtocol? ActiveProtocol => _activeTransport?.Protocol;

    public async Task<EndpointProbeResult> ConnectAsync(AegisSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        X25519KeyPair clientKeys = _keyGenerator.GenerateX25519();
        TunnelEndpoint provisioned = await _provisioner.ProvisionAnonymousEndpointAsync(clientKeys, ct);

        IReadOnlyList<TunnelEndpoint> candidates =
        [
            provisioned,
            .. AnycastEndpointProber.BuildDefaultCandidates(provisioned.Protocol).Take(4),
        ];

        IReadOnlyList<EndpointProbeResult> ranked = await _prober.ProbeAsync(candidates, ct);
        EndpointProbeResult best = ranked.FirstOrDefault(r => r.HandshakeSucceeded)
            ?? ranked.FirstOrDefault()
            ?? new EndpointProbeResult(provisioned, 0, 0, 0, true, 0);

        TunnelTuningConfig tuning = _config.TunnelTuning;
        LastNegotiatedMtu = await _mtuDiscoverer.DiscoverMtuAsync(
            best.Endpoint.IpAddress,
            best.Endpoint.Port,
            tuning.MinMtu,
            tuning.MaxMtu,
            ct);

        TunnelTuningConfig effectiveTuning = tuning with { MaxMtu = LastNegotiatedMtu };

        foreach (TransportProtocol protocol in BuildLadder(settings.PreferredProtocol))
        {
            if (!_transports.TryGetValue(protocol, out ITunnelTransport? transport))
            {
                continue;
            }

            TunnelEndpoint targetEndpoint = best.Endpoint with
            {
                Protocol = protocol,
                Port = protocol == TransportProtocol.StealthTls ? 443 : best.Endpoint.Port,
                ServerPublicKeyBase64 = best.Endpoint.ServerPublicKeyBase64 ?? provisioned.ServerPublicKeyBase64,
            };

            try
            {
                await transport.ConnectAsync(targetEndpoint, clientKeys, effectiveTuning, ct);
                _activeTransport = transport;
                return best with { Endpoint = targetEndpoint };
            }
            catch (TransportBlockedException ex)
            {
                _logger.Warn("TunnelOrchestrator", $"Transport {protocol} blocked ({ex.Message}); trying next fallback.");
            }
        }

        throw new TransportBlockedException(settings.PreferredProtocol, "All Anycast tunnel transports failed or were blocked.");
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        if (_activeTransport is not null)
        {
            await _activeTransport.DisconnectAsync(ct);
            _activeTransport = null;
        }
    }

    public Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default) =>
        _activeTransport is null
            ? Task.FromResult(new NetworkTraffic(0, 0, DateTime.UtcNow))
            : _activeTransport.GetTrafficAsync(ct);

    private static IEnumerable<TransportProtocol> BuildLadder(TransportProtocol preferred)
    {
        if (preferred is not TransportProtocol.Auto and not TransportProtocol.DpiBypass)
        {
            yield return preferred;
        }

        foreach (TransportProtocol proto in DefaultFallbackChain)
        {
            if (proto != preferred)
            {
                yield return proto;
            }
        }
    }
}
