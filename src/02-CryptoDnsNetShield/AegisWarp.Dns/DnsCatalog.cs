using AegisWarp.Dns.Contracts;
using Autofac;

namespace AegisWarp.Dns;

public static class DefaultEncryptedDnsCatalog
{
    public static IReadOnlyList<DnsUpstreamEndpoint> BootstrapProviders { get; } =
    [
        new("Cloudflare", DnsTransportKind.Doh, "https://cloudflare-dns.com/dns-query", SupportsEch: true),
        new("Quad9", DnsTransportKind.Doh, "https://dns.quad9.net/dns-query", SupportsEch: false),
        new("Google", DnsTransportKind.Doh, "https://dns.google/dns-query", SupportsEch: true),
        new("NextDNS", DnsTransportKind.Doh, "https://dns.nextdns.io/dns-query", SupportsEch: true),
    ];
}

public sealed class DnsModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<DnsResponseCache>().AsSelf().SingleInstance();
        builder.RegisterType<HttpAndTlsDnsWireTransport>().As<IDnsWireTransport>().SingleInstance();
        builder.RegisterType<EncryptedDnsResolver>()
            .As<IEncryptedDnsResolver>()
            .As<IEchConfigResolver>()
            .SingleInstance();
        builder.RegisterType<LocalDnsProxyServer>()
            .As<ILocalDnsProxyServer>()
            .AsSelf()
            .SingleInstance();
        builder.RegisterType<RadixNetShieldFilterEngine>()
            .As<INetShieldFilterEngine>()
            .AsSelf()
            .SingleInstance();
        builder.RegisterType<NetShieldBlocklistUpdater>().As<INetShieldBlocklistUpdater>().SingleInstance();
    }
}
