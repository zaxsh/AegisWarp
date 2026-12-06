using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AegisWarp.Common.Core;
using AegisWarp.Crypto.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.Serialization.Contracts;

namespace AegisWarp.Engines.Tunnel;

public sealed record WarpAnonymousCredential(
    string DeviceId,
    string PrivateKeyBase64,
    string PublicKeyBase64,
    string PeerPublicKeyBase64,
    string ClientIpv4,
    string ClientIpv6,
    byte[] ClientIdReserved,
    string EndpointHost,
    int EndpointPort,
    DateTime ProvisionedAtUtc);

public sealed class WarpAnonymousProvisioner(
    IKeyPairGenerator keyPairGenerator,
    IProtectedFileStorage protectedStorage,
    string? credentialFilePath = null,
    HttpMessageHandler? httpHandler = null) : IAnycastProvisioner
{
    public const string DefaultRegistrationEndpoint = "https://api.cloudflareclient.com/v0a2158/reg";

    private readonly string _credentialFilePath = credentialFilePath
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "AegisWarp",
            "warp_anonymous_device.dpapi");

    private readonly DataProtectionScope _dpapiScope = credentialFilePath is null
        ? DataProtectionScope.LocalMachine
        : DataProtectionScope.CurrentUser;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<TunnelEndpoint> ProvisionAnonymousEndpointAsync(X25519KeyPair clientKeys, CancellationToken ct = default)
    {
        try
        {
            WarpAnonymousCredential credential = await ProvisionOrLoadCredentialAsync(clientKeys, ct);
            return new TunnelEndpoint(
                IpAddress: credential.EndpointHost,
                Port: credential.EndpointPort,
                Protocol: TransportProtocol.WireGuardUdp,
                ServerPublicKeyBase64: credential.PeerPublicKeyBase64);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Fallback cleanly to local Anycast endpoint if offline or rate-limited
            return new TunnelEndpoint(
                IpAddress: "162.159.193.1",
                Port: 2408,
                Protocol: TransportProtocol.WireGuardUdp,
                ServerPublicKeyBase64: null);
        }
    }

    public async Task<WarpAnonymousCredential> ProvisionOrLoadCredentialAsync(
        X25519KeyPair? existingKeys = null,
        CancellationToken ct = default)
    {
        WarpAnonymousCredential? cached = await TryReadCachedCredentialAsync(ct);

        if (cached is not null && !string.IsNullOrWhiteSpace(cached.PeerPublicKeyBase64))
        {
            return cached;
        }

        X25519KeyPair keys = existingKeys ?? keyPairGenerator.GenerateX25519();
        using var httpClient = httpHandler is null
            ? new HttpClient(new SocketsHttpHandler
            {
                UseProxy = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            }, disposeHandler: true)
            { Timeout = TimeSpan.FromSeconds(10) }
            : new HttpClient(httpHandler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(10) };

        var payload = new
        {
            key = keys.PublicKeyBase64,
            install_id = string.Empty,
            fcm_token = string.Empty,
            tos = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.000Z"),
            type = "Windows",
            locale = "en_US",
        };

        using HttpResponseMessage response = await httpClient.PostAsJsonAsync(
            DefaultRegistrationEndpoint,
            payload,
            JsonOptions,
            ct);

        response.EnsureSuccessStatusCode();
        WarpRegResponse? reg = await response.Content.ReadFromJsonAsync<WarpRegResponse>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Empty response from anonymous Anycast registration endpoint.");

        WarpPeer? peer = reg.Config?.Peers?.FirstOrDefault()
            ?? throw new InvalidOperationException("Missing peer configuration in anonymous Anycast registration response.");

        byte[] clientIdBytes = string.IsNullOrWhiteSpace(reg.Config?.ClientId)
            ? new byte[3]
            : Convert.FromBase64String(reg.Config.ClientId);

        (string host, int port) = ParseEndpoint(peer.Endpoint?.V4, "162.159.192.1", 2408);

        var credential = new WarpAnonymousCredential(
            DeviceId: reg.Id ?? Guid.NewGuid().ToString("N"),
            PrivateKeyBase64: keys.PrivateKeyBase64,
            PublicKeyBase64: keys.PublicKeyBase64,
            PeerPublicKeyBase64: peer.PublicKey ?? string.Empty,
            ClientIpv4: reg.Config?.Interface?.Addresses?.V4 ?? "172.16.0.2",
            ClientIpv6: reg.Config?.Interface?.Addresses?.V6 ?? "fd01:5ca1:ab1e::2",
            ClientIdReserved: clientIdBytes,
            EndpointHost: host,
            EndpointPort: port,
            ProvisionedAtUtc: DateTime.UtcNow);

        try
        {
            await protectedStorage.WriteProtectedAsync(
                _credentialFilePath,
                credential,
                _dpapiScope,
                ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
        }

        return credential;
    }

    private async Task<WarpAnonymousCredential?> TryReadCachedCredentialAsync(CancellationToken ct)
    {
        DataProtectionScope alternateScope = _dpapiScope == DataProtectionScope.LocalMachine
            ? DataProtectionScope.CurrentUser
            : DataProtectionScope.LocalMachine;

        foreach (DataProtectionScope scope in new[] { _dpapiScope, alternateScope })
        {
            try
            {
                return await protectedStorage.ReadProtectedAsync<WarpAnonymousCredential>(_credentialFilePath, scope, ct);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
            {
            }
        }

        return null;
    }

    private static (string Host, int Port) ParseEndpoint(string? raw, string fallbackHost, int fallbackPort)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (fallbackHost, fallbackPort);
        }

        int lastColon = raw.LastIndexOf(':');
        if (lastColon > 0 && int.TryParse(raw[(lastColon + 1)..], out int port))
        {
            return (raw[..lastColon].Trim('[', ']'), port);
        }

        return (raw, fallbackPort);
    }

    private sealed record WarpRegResponse(string? Id, WarpConfig? Config);
    private sealed record WarpConfig(string? ClientId, WarpInterface? Interface, List<WarpPeer>? Peers);
    private sealed record WarpInterface(WarpAddresses? Addresses);
    private sealed record WarpAddresses(string? V4, string? V6);
    private sealed record WarpPeer(string? PublicKey, WarpEndpoint? Endpoint);
    private sealed record WarpEndpoint(string? V4, string? V6);
}
