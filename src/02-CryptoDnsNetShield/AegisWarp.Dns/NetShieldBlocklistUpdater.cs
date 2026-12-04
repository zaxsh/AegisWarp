using System.Net;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using AegisWarp.Dns.Contracts;
using AegisWarp.Logging.Contracts;

namespace AegisWarp.Dns;

public sealed record BlocklistParseResult(
    IReadOnlyList<string> BlockedDomains,
    IReadOnlyList<string> AllowlistExceptions,
    string Sha256Hex);

public sealed class NetShieldBlocklistUpdater : INetShieldBlocklistUpdater
{
    private static readonly (string FileName, string[] Urls)[] CommunityFeeds =
    [
        (
            "ads-hagezi-pro.txt",
            [
                "https://raw.githubusercontent.com/hagezi/dns-blocklists/main/adblock/pro.txt",
                "https://cdn.jsdelivr.net/gh/hagezi/dns-blocklists@latest/adblock/pro.txt",
            ]
        ),
        (
            "ads-adguard-dns.txt",
            [
                "https://raw.githubusercontent.com/AdguardTeam/HostlistsRegistry/main/assets/filter_1.txt",
                "https://adguardteam.github.io/HostlistsRegistry/assets/filter_1.txt",
            ]
        ),
        (
            "trackers-shadowwhisperer.txt",
            [
                "https://adguardteam.github.io/HostlistsRegistry/assets/filter_69.txt",
                "https://raw.githubusercontent.com/AdguardTeam/HostlistsRegistry/main/assets/filter_69.txt",
            ]
        ),
        (
            "malware-hagezi-tif.txt",
            [
                "https://raw.githubusercontent.com/hagezi/dns-blocklists/main/adblock/tif.mini.txt",
                "https://cdn.jsdelivr.net/gh/hagezi/dns-blocklists@latest/adblock/tif.mini.txt",
            ]
        ),
    ];

    private readonly INetShieldFilterEngine _filterEngine;
    private readonly IAegisLogger _logger;
    private readonly string _cacheDirectory;
    private readonly bool _enableRemoteDownload;

    public NetShieldBlocklistUpdater(INetShieldFilterEngine filterEngine, IAegisLogger logger)
        : this(
            filterEngine,
            logger,
            ResolveDefaultCacheDirectory(),
            enableRemoteDownload: true)
    {
    }

    public NetShieldBlocklistUpdater(
        INetShieldFilterEngine filterEngine,
        IAegisLogger logger,
        string cacheDirectory,
        bool enableRemoteDownload = false)
    {
        _filterEngine = filterEngine;
        _logger = logger;
        _cacheDirectory = cacheDirectory;
        _enableRemoteDownload = enableRemoteDownload;
    }

    public bool HasCachedFeeds =>
        Directory.Exists(_cacheDirectory) && Directory.EnumerateFiles(_cacheDirectory, "*.txt").Any();

    public async Task<int> RefreshListsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_enableRemoteDownload)
        {
            await DownloadStaleFeedsAsync(ct);
        }

        int loadedCount = 0;

        if (HasCachedFeeds)
        {
            if (_filterEngine is RadixNetShieldFilterEngine radix)
            {
                radix.ResetToSeedRules();
            }
            loadedCount += LoadFromDirectory(_cacheDirectory, ct);
        }

        if (loadedCount == 0)
        {
            // Seed offline built-in protection lists so zero-internet startup works reliably.
            string[] malwareSeed = ["malware.testcategory.invalid", "phishing.testcategory.invalid", "bad-payload.invalid"];
            string[] adSeed = ["doubleclick.net", "googlesyndication.com", "adservice.google.com", "adnxs.com"];
            string[] trackerSeed = ["google-analytics.com", "scorecardresearch.com", "segment.io", "hotjar.com"];

            _filterEngine.LoadDomains(NetShieldCategory.MalwareAndPhishing, malwareSeed);
            _filterEngine.LoadDomains(NetShieldCategory.Advertisement, adSeed);
            _filterEngine.LoadDomains(NetShieldCategory.Tracker, trackerSeed);
            loadedCount = malwareSeed.Length + adSeed.Length + trackerSeed.Length;
        }

        _logger.Info("NetShield", $"NetShield blocklists refreshed ({loadedCount} domain entries loaded locally).");
        return loadedCount;
    }

    private async Task DownloadStaleFeedsAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_cacheDirectory);
        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AegisWarp/0.1");

        DateTime staleCutoffUtc = DateTime.UtcNow.AddHours(-24);
        foreach ((string fileName, string[] urls) in CommunityFeeds)
        {
            ct.ThrowIfCancellationRequested();
            string targetPath = Path.Combine(_cacheDirectory, fileName);
            if (File.Exists(targetPath) && File.GetLastWriteTimeUtc(targetPath) > staleCutoffUtc)
            {
                continue;
            }

            string? lastError = null;
            bool downloaded = false;
            foreach (string url in urls)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    string content = await http.GetStringAsync(url, ct);
                    if (!string.IsNullOrWhiteSpace(content))
                    {
                        string tmpPath = targetPath + ".tmp";
                        await File.WriteAllTextAsync(tmpPath, content, ct);
                        File.Move(tmpPath, targetPath, overwrite: true);
                        _logger.Info("NetShield", $"Downloaded feed '{fileName}' from '{url}'.");
                        downloaded = true;
                        break;
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    lastError = ex.Message;
                }
            }

            if (!downloaded && lastError is not null)
            {
                _logger.Warn("NetShield", $"Skipped remote feed '{fileName}': {lastError}");
            }
        }
    }

    private static string ResolveDefaultCacheDirectory()
    {
        bool isSystem = false;
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            isSystem = identity.IsSystem;
        }
        catch (Exception)
        {
        }

        Environment.SpecialFolder rootFolder = isSystem
            ? Environment.SpecialFolder.CommonApplicationData
            : Environment.SpecialFolder.LocalApplicationData;

        return Path.Combine(Environment.GetFolderPath(rootFolder), "AegisWarp", "Blocklists");
    }

    public static BlocklistParseResult ParseAndVerifyContent(
        string rawContent,
        string? expectedSha256Hex = null)
    {
        ArgumentNullException.ThrowIfNull(rawContent);

        byte[] utf8 = Encoding.UTF8.GetBytes(rawContent);
        string actualSha256 = Convert.ToHexString(SHA256.HashData(utf8));
        if (!string.IsNullOrWhiteSpace(expectedSha256Hex)
            && !string.Equals(actualSha256, expectedSha256Hex.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new CryptographicException($"Blocklist SHA-256 verification failed: expected '{expectedSha256Hex}', actual '{actualSha256}'.");
        }

        var blocked = new List<string>();
        var allowed = new List<string>();

        using var reader = new StringReader(rawContent);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith('!'))
            {
                continue;
            }

            // Strip inline comments
            int commentIndex = trimmed.IndexOf('#');
            if (commentIndex >= 0)
            {
                trimmed = trimmed[..commentIndex].Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }
            }

            // Adblock Plus exception rule: @@||domain^
            if (trimmed.StartsWith("@@||", StringComparison.Ordinal))
            {
                string exDomain = ExtractAbpDomain(trimmed[4..]);
                if (!string.IsNullOrEmpty(exDomain))
                {
                    allowed.Add(exDomain);
                }
                continue;
            }

            // Adblock Plus block rule: ||domain^
            if (trimmed.StartsWith("||", StringComparison.Ordinal))
            {
                string blkDomain = ExtractAbpDomain(trimmed[2..]);
                if (!string.IsNullOrEmpty(blkDomain))
                {
                    blocked.Add(blkDomain);
                }
                continue;
            }

            // Hosts file syntax: 0.0.0.0 domain.tld or 127.0.0.1 domain.tld
            string[] tokens = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            string candidate = tokens.Length >= 2 && IsSinkholePrefix(tokens[0]) ? tokens[1] : tokens[0];
            string normalized = RadixNetShieldFilterEngine.NormalizeDomain(candidate);

            if (IsValidDomainToken(normalized))
            {
                blocked.Add(normalized);
            }
        }

        return new BlocklistParseResult(blocked, allowed, actualSha256);
    }

    private int LoadFromDirectory(string directory, CancellationToken ct)
    {
        int total = 0;
        foreach (string file in Directory.GetFiles(directory, "*.txt"))
        {
            ct.ThrowIfCancellationRequested();
            string content = File.ReadAllText(file);
            BlocklistParseResult parsed = ParseAndVerifyContent(content);
            NetShieldCategory category = DetectCategoryFromFilename(Path.GetFileNameWithoutExtension(file));
            if (parsed.BlockedDomains.Count > 0)
            {
                _filterEngine.LoadDomains(category, parsed.BlockedDomains);
                total += parsed.BlockedDomains.Count;
            }
            if (parsed.AllowlistExceptions.Count > 0)
            {
                _filterEngine.LoadAllowlistExceptions(parsed.AllowlistExceptions);
            }
        }
        return total;
    }

    private static NetShieldCategory DetectCategoryFromFilename(string name)
    {
        if (name.Contains("malware", StringComparison.OrdinalIgnoreCase) || name.Contains("phish", StringComparison.OrdinalIgnoreCase))
        {
            return NetShieldCategory.MalwareAndPhishing;
        }
        if (name.Contains("track", StringComparison.OrdinalIgnoreCase))
        {
            return NetShieldCategory.Tracker;
        }
        if (name.Contains("adult", StringComparison.OrdinalIgnoreCase))
        {
            return NetShieldCategory.AdultContent;
        }
        return NetShieldCategory.Advertisement;
    }

    private static string ExtractAbpDomain(string remainder)
    {
        int caret = remainder.IndexOf('^');
        if (caret <= 0)
        {
            return string.Empty;
        }

        string suffix = remainder[(caret + 1)..].Trim();
        if (suffix.Length > 0
            && !suffix.Equals("$important", StringComparison.OrdinalIgnoreCase)
            && !suffix.Equals("$all", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        string raw = remainder[..caret];
        if (raw.IndexOfAny(['/', '*', '$', ':']) >= 0)
        {
            return string.Empty;
        }

        string normalized = RadixNetShieldFilterEngine.NormalizeDomain(raw);
        return IsValidDomainToken(normalized) ? normalized : string.Empty;
    }

    private static bool IsSinkholePrefix(string token)
        => token is "0.0.0.0" or "127.0.0.1" or "::" or "::1";

    private static bool IsValidDomainToken(string domain)
        => domain.Length >= 3
           && domain.Contains('.')
           && !domain.Contains('/')
           && !domain.Contains('*')
           && domain is not ("localhost" or "localhost.localdomain" or "local");
}
