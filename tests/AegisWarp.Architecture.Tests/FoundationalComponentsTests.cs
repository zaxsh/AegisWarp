using AegisWarp.Client.EventMessaging;
using AegisWarp.Common.Core;
using AegisWarp.Common.Installers;
using AegisWarp.Configurations;
using AegisWarp.Configurations.Contracts;
using AegisWarp.EntityMapping;
using AegisWarp.EntityMapping.Contracts;
using AegisWarp.Logging;
using AegisWarp.ProcessCommunication.Contracts;
using AegisWarp.ProcessCommunication.EntityMapping;
using Autofac;
using Xunit;

namespace AegisWarp.Architecture.Tests;

public sealed class FoundationalComponentsTests
{
    public sealed record TestPingMessage(string Payload);

    public sealed class TestPingReceiver : IEventMessageReceiver<TestPingMessage>
    {
        public string? LastPayload { get; private set; }
        public void Receive(TestPingMessage message) => LastPayload = message.Payload;
    }

    [Fact]
    public void InMemoryRingLogger_BoundsCapacityAndRedactsSensitiveData()
    {
        var logger = new InMemoryRingLogger(capacity: 3);
        logger.Info("Auth", "Bearer super-secret-token from 192.168.1.44");
        logger.Info("Net", "msg 2");
        logger.Info("Net", "msg 3");
        logger.Info("Net", "msg 4");

        var entries = logger.Snapshot();
        Assert.Equal(3, entries.Count);
        Assert.DoesNotContain(entries, e => e.Message.Contains("super-secret-token", StringComparison.Ordinal));

        string redacted = InMemoryRingLogger.RedactSensitiveData("Authorization Bearer abc123 connecting 203.0.113.10");
        Assert.DoesNotContain("abc123", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("203.0.113.10", redacted, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", redacted, StringComparison.Ordinal);
        Assert.Contains("[REDACTED-IP]", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void EventMessageReceiverActivationModule_AutoRegistersReceiversResolvedFromAutofac()
    {
        var builder = new ContainerBuilder();
        builder.RegisterAssemblyModule<EventMessagingModule>();
        builder.RegisterType<TestPingReceiver>().AsSelf().SingleInstance();
        using IContainer container = builder.Build();

        var receiver = container.Resolve<TestPingReceiver>();
        var sender = container.Resolve<IEventMessageSender>();
        sender.Send(new TestPingMessage("hello-aegis"));

        Assert.Equal("hello-aegis", receiver.LastPayload);
    }

    [Fact]
    public void BuiltInProfilesAndConflictResolver_WorkCleanly()
    {
        var profiles = BuiltInProfilesProvider.GetBuiltInProfiles();
        Assert.Equal(4, profiles.Count);
        Assert.Contains(profiles, p => p.Settings.Mode == OperatingMode.SmartHybrid);

        var resolver = new SettingsConflictResolver();
        var conflicting = new AegisSettings
        {
            Mode = OperatingMode.ZeroVpnIpAccelerator,
            KillSwitch = KillSwitchMode.Permanent,
            CustomDnsServers = ["1.1.1.1"],
            NetShield = NetShieldLevel.MalwareAdsAndTrackers,
        };

        var conflicts = resolver.DetectConflicts(conflicting);
        Assert.Equal(2, conflicts.Count);

        var resolved = resolver.ResolveConflicts(conflicting);
        Assert.Equal(NetShieldLevel.Off, resolved.NetShield);
        Assert.Equal(KillSwitchMode.Off, resolved.KillSwitch);
    }

    [Fact]
    public void EntityMapper_MapsCoreAndIpcEnums()
    {
        var builder = new ContainerBuilder();
        builder
            .RegisterAssemblyModule<EntityMappingModule>()
            .RegisterAssemblyModule<ProcessCommunicationEntityMappingModule>();
        using IContainer container = builder.Build();

        var mapper = container.Resolve<IEntityMapper>();
        Assert.Equal(OperatingModeIpc.SmartHybrid, mapper.Map<OperatingMode, OperatingModeIpc>(OperatingMode.SmartHybrid));
        Assert.Equal(TunnelStatus.Connected, mapper.Map<TunnelStatusIpc, TunnelStatus>(TunnelStatusIpc.Connected));
    }
}
