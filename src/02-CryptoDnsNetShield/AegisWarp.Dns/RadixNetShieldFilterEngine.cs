using AegisWarp.Common.Core;
using AegisWarp.Dns.Contracts;

namespace AegisWarp.Dns;

public sealed class RadixNetShieldFilterEngine : INetShieldFilterEngine
{
    private sealed class TrieNode
    {
        public NetShieldCategory Category { get; set; } = NetShieldCategory.None;
        public Dictionary<string, TrieNode>? Children { get; set; }
    }

    private readonly ReaderWriterLockSlim _lock = new();
    private TrieNode _blockRoot = new();
    private TrieNode _listAllowRoot = new();
    private TrieNode _userAllowRoot = new();
    private TrieNode _userBlockRoot = new();
    private int _ruleCount;

    private long _malwareBlocked;
    private long _adsBlocked;
    private long _trackersBlocked;
    private long _adultBlocked;
    private string? _lastBlockedDomain;

    public RadixNetShieldFilterEngine()
    {
        LoadSeedDomainsCore();
    }

    public int RuleCount => Volatile.Read(ref _ruleCount);
    public event EventHandler<BlockedDomainEvent>? DomainBlocked;

    public void ResetToSeedRules()
    {
        _lock.EnterWriteLock();
        try
        {
            _blockRoot = new TrieNode();
            _listAllowRoot = new TrieNode();
            _ruleCount = 0;
            LoadSeedDomainsCore();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public void RecordExternalBlock(string domain, NetShieldCategory category)
    {
        if (category == NetShieldCategory.None || string.IsNullOrWhiteSpace(domain))
        {
            return;
        }

        string normalized = NormalizeDomain(domain);
        if (normalized.Length > 0)
        {
            RecordBlocked(normalized, category);
        }
    }

    public NetShieldStats GetStats()
    {
        return new NetShieldStats(
            Interlocked.Read(ref _malwareBlocked),
            Interlocked.Read(ref _adsBlocked),
            Interlocked.Read(ref _trackersBlocked),
            Interlocked.Read(ref _adultBlocked),
            DateTime.UtcNow);
    }

    public string? LastBlockedDomain => Volatile.Read(ref _lastBlockedDomain);

    public NetShieldCategory Evaluate(string domain, NetShieldLevel level)
    {
        if (level == NetShieldLevel.Off || string.IsNullOrWhiteSpace(domain))
        {
            return NetShieldCategory.None;
        }

        string normalized = NormalizeDomain(domain);
        if (normalized.Length == 0)
        {
            return NetShieldCategory.None;
        }

        NetShieldCategory result;
        _lock.EnterReadLock();
        try
        {
            if (MatchReversedLabels(_userAllowRoot, normalized) != NetShieldCategory.None)
            {
                return NetShieldCategory.None;
            }

            if (MatchReversedLabels(_userBlockRoot, normalized) != NetShieldCategory.None)
            {
                result = NetShieldCategory.CustomBlock;
            }
            else if (MatchReversedLabels(_listAllowRoot, normalized) != NetShieldCategory.None)
            {
                return NetShieldCategory.None;
            }
            else
            {
                NetShieldCategory matched = MatchReversedLabels(_blockRoot, normalized);
                result = IsEnabledForLevel(matched, level) ? matched : NetShieldCategory.None;
            }
        }
        finally
        {
            _lock.ExitReadLock();
        }

        if (result != NetShieldCategory.None)
        {
            RecordBlocked(normalized, result);
        }

        return result;
    }

    public void LoadDomains(NetShieldCategory category, IEnumerable<string> domains)
    {
        ArgumentNullException.ThrowIfNull(domains);
        if (category == NetShieldCategory.None)
        {
            return;
        }

        _lock.EnterWriteLock();
        try
        {
            LoadDomainsCore(category, domains);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private void LoadDomainsCore(NetShieldCategory category, IEnumerable<string> domains)
    {
        foreach (string raw in domains)
        {
            string norm = NormalizeDomain(raw);
            if (norm.Length > 0)
            {
                InsertReversedLabels(_blockRoot, norm, category);
                _ruleCount++;
            }
        }
    }

    public void LoadAllowlistExceptions(IEnumerable<string> domains)
    {
        ArgumentNullException.ThrowIfNull(domains);

        _lock.EnterWriteLock();
        try
        {
            foreach (string raw in domains)
            {
                string norm = NormalizeDomain(raw);
                if (norm.Length > 0)
                {
                    InsertReversedLabels(_listAllowRoot, norm, NetShieldCategory.CustomBlock);
                }
            }
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public void SetUserOverrides(IEnumerable<string> allowlist, IEnumerable<string> blocklist)
    {
        ArgumentNullException.ThrowIfNull(allowlist);
        ArgumentNullException.ThrowIfNull(blocklist);

        var nextAllow = new TrieNode();
        foreach (string raw in allowlist)
        {
            string norm = NormalizeDomain(raw);
            if (norm.Length > 0)
            {
                InsertReversedLabels(nextAllow, norm, NetShieldCategory.CustomBlock);
            }
        }

        var nextBlock = new TrieNode();
        foreach (string raw in blocklist)
        {
            string norm = NormalizeDomain(raw);
            if (norm.Length > 0)
            {
                InsertReversedLabels(nextBlock, norm, NetShieldCategory.CustomBlock);
            }
        }

        _lock.EnterWriteLock();
        try
        {
            _userAllowRoot = nextAllow;
            _userBlockRoot = nextBlock;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private void RecordBlocked(string domain, NetShieldCategory category)
    {
        switch (category)
        {
            case NetShieldCategory.MalwareAndPhishing:
                Interlocked.Increment(ref _malwareBlocked);
                break;
            case NetShieldCategory.Advertisement:
            case NetShieldCategory.CustomBlock:
                Interlocked.Increment(ref _adsBlocked);
                break;
            case NetShieldCategory.Tracker:
                Interlocked.Increment(ref _trackersBlocked);
                break;
            case NetShieldCategory.AdultContent:
                Interlocked.Increment(ref _adultBlocked);
                break;
        }

        Volatile.Write(ref _lastBlockedDomain, domain);
        DomainBlocked?.Invoke(this, new BlockedDomainEvent(domain, category, DateTime.UtcNow));
    }

    private static bool IsEnabledForLevel(NetShieldCategory category, NetShieldLevel level) => category switch
    {
        NetShieldCategory.MalwareAndPhishing => level >= NetShieldLevel.MalwareAndPhishing,
        NetShieldCategory.Advertisement => level >= NetShieldLevel.MalwareAdsAndTrackers,
        NetShieldCategory.Tracker => level >= NetShieldLevel.MalwareAdsAndTrackers,
        NetShieldCategory.AdultContent => level >= NetShieldLevel.MalwareAdsTrackersAndAdult,
        NetShieldCategory.CustomBlock => level >= NetShieldLevel.MalwareAndPhishing,
        _ => false,
    };

    private static void InsertReversedLabels(TrieNode root, string normalizedDomain, NetShieldCategory category)
    {
        TrieNode current = root;
        int end = normalizedDomain.Length;
        while (end > 0)
        {
            int dot = normalizedDomain.LastIndexOf('.', end - 1);
            string label = dot >= 0
                ? normalizedDomain[(dot + 1)..end]
                : normalizedDomain[..end];

            current.Children ??= new Dictionary<string, TrieNode>(StringComparer.Ordinal);
            if (!current.Children.TryGetValue(label, out TrieNode? next))
            {
                next = new TrieNode();
                current.Children[label] = next;
            }
            current = next;
            end = dot;
        }

        if (CategoryPriority(category) >= CategoryPriority(current.Category))
        {
            current.Category = category;
        }
    }

    private static int CategoryPriority(NetShieldCategory category) => category switch
    {
        NetShieldCategory.None => 0,
        NetShieldCategory.Advertisement => 1,
        NetShieldCategory.AdultContent => 2,
        NetShieldCategory.Tracker => 3,
        NetShieldCategory.MalwareAndPhishing => 4,
        NetShieldCategory.CustomBlock => 5,
        _ => 0,
    };

    private static NetShieldCategory MatchReversedLabels(TrieNode root, string normalizedDomain)
    {
        TrieNode current = root;
        NetShieldCategory bestMatch = NetShieldCategory.None;

        int end = normalizedDomain.Length;
        while (end > 0)
        {
            if (current.Children is null)
            {
                break;
            }

            int dot = normalizedDomain.LastIndexOf('.', end - 1);
            string label = dot >= 0
                ? normalizedDomain[(dot + 1)..end]
                : normalizedDomain[..end];

            if (!current.Children.TryGetValue(label, out TrieNode? next))
            {
                break;
            }

            current = next;
            if (current.Category != NetShieldCategory.None
                && CategoryPriority(current.Category) >= CategoryPriority(bestMatch))
            {
                bestMatch = current.Category;
            }
            end = dot;
        }

        return bestMatch;
    }

    internal static string NormalizeDomain(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }
        return raw.Trim().Trim('.').ToLowerInvariant();
    }

    private void LoadSeedDomainsCore()
    {
        LoadDomainsCore(NetShieldCategory.MalwareAndPhishing, [
            "malware.testcategory.invalid",
            "phishing.testcategory.invalid",
            "ransom-drop.invalid",
        ]);
        LoadDomainsCore(NetShieldCategory.Advertisement, [
            "doubleclick.net",
            "googlesyndication.com",
            "googleadservices.com",
            "adservice.google.com",
            "adservice.google.com.tr",
            "googletagservices.com",
            "imasdk.googleapis.com",
            "video-ad-stats.googlesyndication.com",
            "ad.youtube.com",
            "ads.youtube.com",
            "2mdn.net",
            "s0.2mdn.net",
            "ads.yahoo.com",
            "taboola.com",
            "outbrain.com",
            "outbrainimg.com",
            "criteo.com",
            "criteo.net",
            "pubmatic.com",
            "openx.net",
            "rubiconproject.com",
            "casalemedia.com",
            "media.net",
            "adroll.com",
            "popads.net",
            "popcash.net",
            "propellerads.com",
            "exoclick.com",
            "mgid.com",
            "revcontent.com",
            "teads.tv",
            "sharethrough.com",
            "3lift.com",
            "amazon-adsystem.com",
            "ads.twitter.com",
            "ads.tiktok.com",
            "ads.linkedin.com",
            "ads.reddit.com",
            "ads.pinterest.com",
            "unityads.unity3d.com",
            "applovin.com",
            "vungle.com",
            "ironsrc.com",
            "chartboost.com",
            "an.yandex.ru",
            "adform.net",
            "adition.com",
            "adcolony.com",
            "smartadserver.com",
            "serving-sys.com",
            "moatads.com",
            "adnxs.com",
            "adsafeprotected.com",
            "doubleverify.com",
            "bidswitch.net",
            "lijit.com",
            "yieldmo.com",
            "sovrn.com",
            "indexww.com",
            "rlcdn.com",
            "tapad.com",
            "zemanta.com",
            "undertone.com",
            "kargo.com",
            "adsrvr.org",
            "vidoomy.com",
            "seedtag.com",
            "gumgum.com",
            "dable.io",
            "mediavine.com",
            "richaudience.com",
            "smartclip.net",
            "spotxchange.com",
            "inmobi.com",
            "adskeeper.com",
            "adskeeper.co.uk",
            // Regional / Turkish publisher ad networks & ad subdomains
            "adv.sozcu.com.tr",
            "av2.sozcu.com.tr",
            "ad.hurriyet.com.tr",
            "ad.milliyet.com.tr",
            "ads.mynet.com",
            "medyanetads.com",
            "reklamstore.com",
            "virgul.com",
            "admost.com",
            // Anti-adblock detector & paywall-nag scripts
            "getadmiral.com",
            "blockadblock.com",
            "fundingchoicesmessages.google.com",
            "btloader.com",
            "ad-shield.io",
            "adblockanalytics.com",
            "detectadblock.com",
            "antiblock.org",
            "addefend.com",
        ]);
        LoadDomainsCore(NetShieldCategory.Tracker, [
            "google-analytics.com",
            "googletagmanager.com",
            "scorecardresearch.com",
            "segment.io",
            "segment.com",
            "mixpanel.com",
            "hotjar.com",
            "fullstory.com",
            "amplitude.com",
            "branch.io",
            "adjust.com",
            "appsflyer.com",
            "onesignal.com",
            "clarity.ms",
            "newrelic.com",
            "bugsnag.com",
            "quantserve.com",
            "quantcount.com",
            "mc.yandex.ru",
            "metrica.yandex.com",
            "omtrdc.net",
            "demdex.net",
            "krxd.net",
            "bluekai.com",
            "mathtag.com",
            "turn.com",
            "chartbeat.com",
            "parsely.com",
            "heapanalytics.com",
            "mouseflow.com",
            "luckyorange.com",
            "crazyegg.com",
            "gemius.pl",
            "static.qovani.com",
            "bat.bing.com",
            "analytics.tiktok.com",
            "analytics.yahoo.com",
            "crwdcntrl.net",
            "exelator.com",
            "eyeota.net",
            "simpli.fi",
            "everesttech.net",
            "agkn.com",
            "w55c.net",
        ]);
    }
}
