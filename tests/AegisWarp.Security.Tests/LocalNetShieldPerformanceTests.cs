using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AegisWarp.Common.Core;
using AegisWarp.Dns;
using AegisWarp.Dns.Contracts;
using AegisWarp.Logging;
using AegisWarp.OperatingSystems;
using Xunit;

namespace AegisWarp.Security.Tests;

public sealed class LocalNetShieldPerformanceTests
{
    [Fact]
    public void RadixNetShield_EvaluatesLevelsAllowlistAndSubdomainSuffixesAccurately()
    {
        var engine = new RadixNetShieldFilterEngine();
        engine.LoadDomains(NetShieldCategory.AdultContent, ["adult.example.invalid"]);

        Assert.Equal(NetShieldCategory.None, engine.Evaluate("doubleclick.net", NetShieldLevel.Off));
        Assert.Equal(NetShieldCategory.None, engine.Evaluate("doubleclick.net", NetShieldLevel.MalwareAndPhishing));
        Assert.Equal(NetShieldCategory.Advertisement, engine.Evaluate("ads.sub.doubleclick.net", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.MalwareAndPhishing, engine.Evaluate("malware.testcategory.invalid", NetShieldLevel.MalwareAndPhishing));
        Assert.Equal(NetShieldCategory.None, engine.Evaluate("adult.example.invalid", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.AdultContent, engine.Evaluate("adult.example.invalid", NetShieldLevel.MalwareAdsTrackersAndAdult));

        // User allowlist overrides category block; user blocklist overrides normal sites
        engine.SetUserOverrides(["doubleclick.net"], ["telemetry.vendor.example"]);
        Assert.Equal(NetShieldCategory.None, engine.Evaluate("sub.doubleclick.net", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.CustomBlock, engine.Evaluate("sub.telemetry.vendor.example", NetShieldLevel.MalwareAndPhishing));
    }

    [Fact]
    public void RadixNetShield_MixedAdvertisementRulesCannotDowngradeTrackerCategoryOrStats()
    {
        var engine = new RadixNetShieldFilterEngine();
        engine.LoadDomains(NetShieldCategory.Advertisement, ["google-analytics.com"]);

        Assert.Equal(NetShieldCategory.Tracker, engine.Evaluate("www.google-analytics.com", NetShieldLevel.MalwareAdsAndTrackers));
        NetShieldStats stats = engine.GetStats();
        Assert.Equal(1, stats.TrackersBlocked);
        Assert.Equal(0, stats.AdsBlocked);
    }

    [Fact]
    public void RadixNetShield_Handles100kDomainsAnd10kLookupsWellUnderThreshold()
    {
        var engine = new RadixNetShieldFilterEngine();
        var bulk = Enumerable.Range(0, 100_000).Select(i => $"tracker{i}.bulknetshield.invalid");
        engine.LoadDomains(NetShieldCategory.Tracker, bulk);

        // Warmup JIT
        _ = engine.Evaluate("tracker1.bulknetshield.invalid", NetShieldLevel.MalwareAdsAndTrackers);

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 10_000; i++)
        {
            NetShieldCategory cat = engine.Evaluate($"sub.tracker{i % 100_000}.bulknetshield.invalid", NetShieldLevel.MalwareAdsAndTrackers);
            Assert.Equal(NetShieldCategory.Tracker, cat);
        }
        sw.Stop();

        // 10,000 reversed-label Trie lookups must finish cleanly in < 100ms (0.01 ms avg << 1 ms)
        Assert.True(sw.ElapsedMilliseconds < 100, $"Expected 10k lookups in <100ms, actual {sw.ElapsedMilliseconds}ms.");
        NetShieldStats stats = engine.GetStats();
        Assert.True(stats.TrackersBlocked >= 10_000);
    }

    [Fact]
    public void BlocklistUpdater_ParsesHostsAndAdblock_AndVerifiesSha256()
    {
        const string sampleList = """
            # Comment line
            ! Adblock comment
            0.0.0.0 ad.hosts.example
            127.0.0.1 tracker.hosts.example # inline comment
            ||abp-ad.example^
            ||important-ad.example^$important
            ||sozcu.com.tr/ads/*
            ||scoped-ad.example^$third-party
            ||domain-scoped.example^$domain=foo.com
            @@||safe-exception.example^
            """;

        string shaHex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sampleList)));
        BlocklistParseResult result = NetShieldBlocklistUpdater.ParseAndVerifyContent(sampleList, shaHex);

        Assert.Contains("ad.hosts.example", result.BlockedDomains);
        Assert.Contains("tracker.hosts.example", result.BlockedDomains);
        Assert.Contains("abp-ad.example", result.BlockedDomains);
        Assert.Contains("important-ad.example", result.BlockedDomains);
        Assert.DoesNotContain("sozcu.com.tr", result.BlockedDomains);
        Assert.DoesNotContain("scoped-ad.example", result.BlockedDomains);
        Assert.DoesNotContain("domain-scoped.example", result.BlockedDomains);
        Assert.Contains("safe-exception.example", result.AllowlistExceptions);

        Assert.Throws<CryptographicException>(() =>
            NetShieldBlocklistUpdater.ParseAndVerifyContent(sampleList, new string('0', 64)));
    }

    [Fact]
    public void RadixNetShield_BlocksRegionalAdSubdomainsWithoutOverblockingRootAndResetsCleanly()
    {
        var engine = new RadixNetShieldFilterEngine();
        int initialSeedCount = engine.RuleCount;

        Assert.Equal(NetShieldCategory.Advertisement, engine.Evaluate("adv.sozcu.com.tr", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.Advertisement, engine.Evaluate("av2.sozcu.com.tr", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.Advertisement, engine.Evaluate("www.googletagservices.com", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.Advertisement, engine.Evaluate("adservice.google.com.tr", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.Tracker, engine.Evaluate("gatr.hit.gemius.pl", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.None, engine.Evaluate("www.sozcu.com.tr", NetShieldLevel.MalwareAdsAndTrackers));

        engine.SetUserOverrides(["adv.sozcu.com.tr"], ["custom-block.example"]);
        engine.LoadDomains(NetShieldCategory.Advertisement, ["temp-ad-1.example", "temp-ad-2.example"]);
        Assert.Equal(initialSeedCount + 2, engine.RuleCount);

        engine.ResetToSeedRules();
        Assert.Equal(initialSeedCount, engine.RuleCount);
        Assert.Equal(NetShieldCategory.None, engine.Evaluate("temp-ad-1.example", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.None, engine.Evaluate("adv.sozcu.com.tr", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.CustomBlock, engine.Evaluate("custom-block.example", NetShieldLevel.MalwareAndPhishing));
    }

    [Fact]
    public void WifiSecurityClassifier_FlagsOpenAndWepNetworksAsUnsecured()
    {
        Assert.True(WifiSecurityClassifier.IsUnsecured("Open", "None"));
        Assert.True(WifiSecurityClassifier.IsUnsecured("WPA2-PSK", "WEP40"));
        Assert.False(WifiSecurityClassifier.IsUnsecured("WPA2-PSK", "CCMP-AES"));
        Assert.False(WifiSecurityClassifier.IsUnsecured("WPA3-SAE", "CCMP-AES"));
    }
}
