using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AegisWarp.Logging;
using AegisWarp.OperatingSystems;
using AegisWarp.Serialization.Json;
using Microsoft.Win32;
using Xunit;

namespace AegisWarp.Security.Tests;

public sealed class SystemProxyManagerTests
{
    [Fact]
    public async Task SystemProxyManager_BacksUpAppliesAndRestoresOriginalSettings()
    {
        string subKey = $@"Software\AegisWarpProxyTest_{Guid.NewGuid():N}";
        string backupFile = Path.Combine(Path.GetTempPath(), $"aegis_proxy_bak_{Guid.NewGuid():N}.json");
        try
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(subKey, writable: true))
            {
                key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                key.SetValue("ProxyServer", "corp-proxy.example:8080", RegistryValueKind.String);
                key.SetValue("AutoConfigURL", "http://pac.example/proxy.pac", RegistryValueKind.String);
            }

            var mgr = new WindowsSystemProxyManager(
                RegistryHive.CurrentUser,
                subKey,
                backupFile,
                new SystemTextJsonSerializer(),
                new InMemoryRingLogger(50),
                notifyWinInet: false);

            await mgr.ApplyLocalProxyAsync("127.0.0.1", 10808);
            Assert.True(mgr.IsProxyActive);

            using (RegistryKey? active = Registry.CurrentUser.OpenSubKey(subKey))
            {
                Assert.Equal(1, (int)active!.GetValue("ProxyEnable")!);
                Assert.Equal("127.0.0.1:10808", active.GetValue("ProxyServer") as string);
                Assert.Null(active.GetValue("AutoConfigURL"));
            }

            await mgr.RestoreOriginalProxyAsync();
            Assert.False(mgr.IsProxyActive);
            Assert.False(File.Exists(backupFile));

            using (RegistryKey? restored = Registry.CurrentUser.OpenSubKey(subKey))
            {
                Assert.Equal(0, (int)restored!.GetValue("ProxyEnable")!);
                Assert.Equal("corp-proxy.example:8080", restored.GetValue("ProxyServer") as string);
                Assert.Equal("http://pac.example/proxy.pac", restored.GetValue("AutoConfigURL") as string);
            }
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
            if (File.Exists(backupFile)) File.Delete(backupFile);
        }
    }

    [Fact]
    public async Task WindowsLocalFilterCaManager_CreateSignedLeafCertificate_HasPrivateKeyAndCompletesTlsHandshake()
    {
        using var caKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var caReq = new CertificateRequest("CN=AegisWarp Test CA", caKey, HashAlgorithmName.SHA256);
        caReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        caReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using X509Certificate2 ca = caReq.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(1));

        using X509Certificate2? leaf = WindowsLocalFilterCaManager.CreateSignedLeafCertificate(ca, "www.youtube.com");
        Assert.NotNull(leaf);
        Assert.True(leaf!.HasPrivateKey);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Task serverTask = Task.Run(async () =>
        {
            using TcpClient serverClient = await listener.AcceptTcpClientAsync();
            await using var serverSsl = new SslStream(serverClient.GetStream(), leaveInnerStreamOpen: false);
            await serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = leaf,
                ClientCertificateRequired = false,
            });
        });

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        await using var clientSsl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
        await clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "www.youtube.com",
            RemoteCertificateValidationCallback = (_, cert, _, _) => cert is not null && cert.Subject.Contains("www.youtube.com", StringComparison.OrdinalIgnoreCase),
        });

        await serverTask;
        Assert.True(clientSsl.IsAuthenticated);
    }
}
