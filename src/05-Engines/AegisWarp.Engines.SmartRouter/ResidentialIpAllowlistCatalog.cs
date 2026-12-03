namespace AegisWarp.Engines.SmartRouter;

public static class ResidentialIpAllowlistCatalog
{
    public static IReadOnlyDictionary<string, string[]> CategorizedSuffixes { get; } =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Government"] =
            [
                ".gov",
                ".gov.tr",
                ".gov.uk",
                ".edu",
                "turkiye.gov.tr",
                "edevlet.gov.tr",
                "irs.gov",
                "login.gov",
            ],
            ["BankingAndPayments"] =
            [
                "paypal.com",
                "stripe.com",
                "chase.com",
                "bankofamerica.com",
                "garantibbva.com.tr",
                "isbank.com.tr",
                "akbank.com",
                "yapikredi.com.tr",
                "wise.com",
                "revolut.com",
            ],
            ["CompetitiveGamingAntiCheat"] =
            [
                "riotgames.com",
                "battle.net",
                "steampowered.com",
                "epicgames.com",
                "easyanticheat.net",
                "battleye.com",
                "faceit.com",
            ],
            ["StreamingAndCaptcha"] =
            [
                "netflix.com",
                "primevideo.com",
                "disneyplus.com",
                "hulu.com",
                "max.com",
            ],
        };

    public static IReadOnlyList<string> SensitiveDomainSuffixes { get; } =
        CategorizedSuffixes.Values.SelectMany(v => v).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public static bool TryMatchSensitiveCategory(string domain, out string? category)
    {
        category = null;
        if (string.IsNullOrWhiteSpace(domain))
        {
            return false;
        }

        string normalized = domain.Trim().TrimEnd('.').ToLowerInvariant();

        foreach ((string catName, string[] patterns) in CategorizedSuffixes)
        {
            foreach (string pattern in patterns)
            {
                if (pattern.StartsWith('.'))
                {
                    if (normalized.EndsWith(pattern, StringComparison.OrdinalIgnoreCase))
                    {
                        category = catName;
                        return true;
                    }
                }
                else if (string.Equals(normalized, pattern, StringComparison.OrdinalIgnoreCase) ||
                         normalized.EndsWith("." + pattern, StringComparison.OrdinalIgnoreCase))
                {
                    category = catName;
                    return true;
                }
            }
        }

        return false;
    }
}
