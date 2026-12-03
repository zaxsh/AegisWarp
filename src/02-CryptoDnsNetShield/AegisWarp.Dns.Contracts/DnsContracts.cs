using AegisWarp.Common.Core;

namespace AegisWarp.Dns.Contracts;

public enum DnsTransportKind
{
    Doh = 0,
    Doq = 1,
    Dot = 2,
    Udp = 3,
}

public enum NetShieldCategory
{
    None = 0,
    MalwareAndPhishing = 1,
    Advertisement = 2,
    Tracker = 3,
    AdultContent = 4,
    CustomBlock = 5,
}

public sealed record DnsUpstreamEndpoint(string Name, DnsTransportKind Transport, string UriOrAddress, bool SupportsEch);

public sealed record EchConfigResult(string Host, byte[] RawEchConfig, int TtlSeconds, DateTime UtcTimestamp);

public sealed record DnsQueryResponse(
    byte[] WireBytes,
    int ResponseCode,
    IReadOnlyList<string> Addresses,
    int MinTtlSeconds,
    byte[]? EchConfigBytes);

public sealed record NetShieldStats(
    long MalwareBlocked,
    long AdsBlocked,
    long TrackersBlocked,
    long AdultBlocked,
    DateTime UtcTimestamp);

public sealed record BlockedDomainEvent(string Domain, NetShieldCategory Category, DateTime UtcTimestamp);

public interface IEncryptedDnsResolver
{
    Task<IReadOnlyList<string>> ResolveAsync(string host, CancellationToken ct = default);
    Task<DnsQueryResponse> ExchangeWireAsync(byte[] queryPacket, CancellationToken ct = default);
}

public interface IEchConfigResolver
{
    Task<EchConfigResult?> ResolveEchConfigAsync(string host, CancellationToken ct = default);
}

public interface ILocalDnsProxyServer
{
    bool IsRunning { get; }
    int BoundPort { get; }
    Task StartAsync(int listenPort, CancellationToken ct = default);
    Task StopAsync(CancellationToken ct = default);
}

public interface INetShieldFilterEngine
{
    int RuleCount { get; }
    NetShieldCategory Evaluate(string domain, NetShieldLevel level);
    void LoadDomains(NetShieldCategory category, IEnumerable<string> domains);
    void LoadAllowlistExceptions(IEnumerable<string> domains);
    void SetUserOverrides(IEnumerable<string> allowlist, IEnumerable<string> blocklist);
    void RecordExternalBlock(string domain, NetShieldCategory category);
}

public interface INetShieldBlocklistUpdater
{
    Task<int> RefreshListsAsync(CancellationToken ct = default);
}
