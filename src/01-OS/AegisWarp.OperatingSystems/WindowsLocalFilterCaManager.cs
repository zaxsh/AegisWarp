using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;
using Microsoft.Win32;

namespace AegisWarp.OperatingSystems;

public sealed class WindowsLocalFilterCaManager : ILocalFilterCaManager
{
    private const string CaCommonName = "CN=AegisWarp Local Filter CA";
    private readonly string _certDirectory;
    private readonly string _caPfxPath;
    private readonly IAegisLogger _logger;
    private readonly object _sync = new();
    private readonly ConcurrentDictionary<string, X509Certificate2> _leafCache = new(StringComparer.OrdinalIgnoreCase);

    private X509Certificate2? _caCert;

    public WindowsLocalFilterCaManager(IAegisLogger logger)
        : this(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AegisWarp", "Certs"),
            logger)
    {
    }

    public WindowsLocalFilterCaManager(string certDirectory, IAegisLogger logger)
    {
        _certDirectory = certDirectory;
        _caPfxPath = Path.Combine(certDirectory, "aegis-local-ca.pfx");
        _logger = logger;
    }

    public bool IsTrustedInCurrentUserRoot()
    {
        try
        {
            X509Certificate2? ca = TryLoadCaFromDisk();
            if (ca is null)
            {
                return false;
            }

            using (var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser))
            {
                store.Open(OpenFlags.ReadOnly);
                X509Certificate2Collection matches = store.Certificates.Find(X509FindType.FindByThumbprint, ca.Thumbprint, validOnly: false);
                if (matches.Count > 0)
                {
                    return true;
                }
            }

            if (WindowsSystemProxyManager.IsRunningAsLocalSystem())
            {
                return IsTrustedInLocalMachineOrInteractiveUserRoot(ca.Thumbprint);
            }

            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public bool InstallOrEnsureTrusted()
    {
        lock (_sync)
        {
            try
            {
                X509Certificate2 ca = LoadOrCreateCa();
                using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
                store.Open(OpenFlags.ReadWrite);

                X509Certificate2Collection existing = store.Certificates.Find(X509FindType.FindByThumbprint, ca.Thumbprint, validOnly: false);
                if (existing.Count == 0)
                {
                    using var publicCert = new X509Certificate2(ca.Export(X509ContentType.Cert));
                    store.Add(publicCert);
                }

                _logger.Info("LocalCA", $"AegisWarp Local Filter CA trusted in CurrentUser\\Root (Thumbprint={ca.Thumbprint}).");
                return true;
            }
            catch (Exception ex)
            {
                _logger.Warn("LocalCA", $"Local CA installation declined or failed: {ex.Message}");
                return false;
            }
        }
    }

    public void Uninstall()
    {
        lock (_sync)
        {
            try
            {
                X509Certificate2? ca = TryLoadCaFromDisk();
                using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
                store.Open(OpenFlags.ReadWrite);

                if (ca is not null)
                {
                    X509Certificate2Collection matches = store.Certificates.Find(X509FindType.FindByThumbprint, ca.Thumbprint, validOnly: false);
                    foreach (X509Certificate2 match in matches)
                    {
                        store.Remove(match);
                    }
                }
                else
                {
                    X509Certificate2Collection byName = store.Certificates.Find(X509FindType.FindBySubjectDistinguishedName, CaCommonName, validOnly: false);
                    foreach (X509Certificate2 match in byName)
                    {
                        store.Remove(match);
                    }
                }

                _caCert?.Dispose();
                _caCert = null;
                foreach (X509Certificate2 leaf in _leafCache.Values)
                {
                    leaf.Dispose();
                }
                _leafCache.Clear();

                if (File.Exists(_caPfxPath))
                {
                    File.Delete(_caPfxPath);
                }

                _logger.Info("LocalCA", "Removed AegisWarp Local Filter CA from CurrentUser\\Root.");
            }
            catch (Exception ex)
            {
                _logger.Warn("LocalCA", $"Failed to uninstall Local Filter CA: {ex.Message}");
            }
        }
    }

    public X509Certificate2? IssueLeafCertificate(string host)
    {
        if (string.IsNullOrWhiteSpace(host) || !IsTrustedInCurrentUserRoot())
        {
            return null;
        }

        string normalizedHost = host.Trim().ToLowerInvariant();
        if (_leafCache.TryGetValue(normalizedHost, out X509Certificate2? cached) && cached.NotAfter > DateTime.UtcNow.AddDays(1))
        {
            return cached;
        }

        lock (_sync)
        {
            if (_leafCache.TryGetValue(normalizedHost, out cached) && cached.NotAfter > DateTime.UtcNow.AddDays(1))
            {
                return cached;
            }

            X509Certificate2? ca = TryLoadCaFromDisk();
            if (ca is null)
            {
                return null;
            }

            X509Certificate2? exportable = CreateSignedLeafCertificate(ca, normalizedHost);
            if (exportable is null)
            {
                return null;
            }

            _leafCache[normalizedHost] = exportable;
            return exportable;
        }
    }

    public static X509Certificate2? CreateSignedLeafCertificate(X509Certificate2 ca, string normalizedHost)
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN={normalizedHost}", ecdsa, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName(normalizedHost);
        req.CertificateExtensions.Add(sanBuilder.Build());
        if (ca.Extensions["2.5.29.14"] is not null)
        {
            req.CertificateExtensions.Add(
                X509AuthorityKeyIdentifierExtension.CreateFromCertificate(ca, includeKeyIdentifier: true, includeIssuerAndSerial: false));
        }

        byte[] serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset caNotAfter = new(ca.NotAfter.ToUniversalTime(), TimeSpan.Zero);
        DateTimeOffset leafNotAfter = now.AddDays(30) <= caNotAfter ? now.AddDays(30) : caNotAfter;
        using X509Certificate2 ephemeral = req.Create(ca, now.AddMinutes(-5), leafNotAfter, serial);
        using X509Certificate2 withKey = ephemeral.CopyWithPrivateKey(ecdsa);
        var exportable = new X509Certificate2(withKey.Export(X509ContentType.Pfx, string.Empty), string.Empty, X509KeyStorageFlags.Exportable);
        if (!exportable.HasPrivateKey)
        {
            exportable.Dispose();
            return null;
        }

        return exportable;
    }

    private X509Certificate2? TryLoadCaFromDisk()
    {
        if (_caCert is not null && _caCert.NotAfter > DateTime.UtcNow.AddDays(7))
        {
            return _caCert;
        }

        foreach (string candidatePath in EnumerateCandidateCaPfxPaths())
        {
            if (!File.Exists(candidatePath))
            {
                continue;
            }

            try
            {
                var loaded = new X509Certificate2(candidatePath, string.Empty, X509KeyStorageFlags.Exportable);
                if (loaded.HasPrivateKey && loaded.NotAfter > DateTime.UtcNow.AddDays(1))
                {
                    _caCert = loaded;
                    return _caCert;
                }
                loaded.Dispose();
            }
            catch (Exception)
            {
            }
        }

        return null;
    }

    private IEnumerable<string> EnumerateCandidateCaPfxPaths()
    {
        yield return _caPfxPath;

        if (!WindowsSystemProxyManager.IsRunningAsLocalSystem())
        {
            yield break;
        }

        string commonPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "AegisWarp",
            "Certs",
            "aegis-local-ca.pfx");
        yield return commonPath;

        string usersRoot = Path.Combine(Environment.GetEnvironmentVariable("SystemDrive") ?? "C:", "Users");
        if (!Directory.Exists(usersRoot))
        {
            yield break;
        }

        List<string> userCertPaths = [];
        try
        {
            foreach (string userDir in Directory.EnumerateDirectories(usersRoot))
            {
                string candidate = Path.Combine(userDir, "AppData", "Local", "AegisWarp", "Certs", "aegis-local-ca.pfx");
                if (File.Exists(candidate))
                {
                    userCertPaths.Add(candidate);
                }
            }
        }
        catch (Exception)
        {
        }

        userCertPaths.Sort((a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
        foreach (string path in userCertPaths)
        {
            yield return path;
        }
    }

    internal static bool IsTrustedInLocalMachineOrInteractiveUserRoot(string thumbprint)
    {
        if (string.IsNullOrWhiteSpace(thumbprint))
        {
            return false;
        }

        string normalizedThumbprint = thumbprint.Trim().ToUpperInvariant();
        try
        {
            using var machineStore = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
            machineStore.Open(OpenFlags.ReadOnly);
            if (machineStore.Certificates.Find(X509FindType.FindByThumbprint, normalizedThumbprint, validOnly: false).Count > 0)
            {
                return true;
            }
        }
        catch (Exception)
        {
        }

        try
        {
            foreach (string sid in Registry.Users.GetSubKeyNames())
            {
                if (sid.Equals(".DEFAULT", StringComparison.OrdinalIgnoreCase)
                    || sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string certKeyPath = $@"{sid}\Software\Microsoft\SystemCertificates\Root\Certificates\{normalizedThumbprint}";
                using RegistryKey? certKey = Registry.Users.OpenSubKey(certKeyPath, writable: false);
                if (certKey is not null)
                {
                    return true;
                }
            }
        }
        catch (Exception)
        {
        }

        return false;
    }

    private X509Certificate2 LoadOrCreateCa()
    {
        X509Certificate2? existing = TryLoadCaFromDisk();
        if (existing is not null)
        {
            return existing;
        }

        Directory.CreateDirectory(_certDirectory);
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest(CaCommonName, ecdsa, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));

        DateTimeOffset now = DateTimeOffset.UtcNow;
        using X509Certificate2 ca = req.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(5));
        byte[] pfxBytes = ca.Export(X509ContentType.Pfx, string.Empty);
        File.WriteAllBytes(_caPfxPath, pfxBytes);

        _caCert = new X509Certificate2(pfxBytes, string.Empty, X509KeyStorageFlags.Exportable);
        return _caCert;
    }
}
