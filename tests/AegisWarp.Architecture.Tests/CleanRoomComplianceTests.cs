using Xunit;

namespace AegisWarp.Architecture.Tests;

public sealed class CleanRoomComplianceTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AegisWarp.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate AegisWarp.sln from test base directory.");
    }

    [Fact]
    public void SourceAndBuildFiles_ContainZeroForbiddenCleanRoomOrTelemetryIdentifiers()
    {
        string repoRoot = FindRepoRoot();

        // Constructed dynamically to avoid self-matching.
        string[] forbiddenTokens =
        [
            string.Concat("Proton", "VPN"),
            string.Concat("Proton ", "AG"),
            string.Concat("proton", ".me"),
            string.Concat("protonpro", ".xyz"),
            string.Concat("Sen", "try"),
            string.Concat("Statistical", "Events"),
            string.Concat("Application", "Insights"),
            string.Concat("Srp", "Authenticator"),
        ];

        var filesToScan = new List<string>();
        foreach (string props in Directory.GetFiles(repoRoot, "Directory.*.props", SearchOption.TopDirectoryOnly))
        {
            filesToScan.Add(props);
        }

        string srcDir = Path.Combine(repoRoot, "src");
        string[] allowedExtensions = [".cs", ".csproj", ".xaml", ".h", ".cpp", ".rs", ".go", ".xml", ".json", ".toml", ".mod"];
        foreach (string file in Directory.EnumerateFiles(srcDir, "*.*", SearchOption.AllDirectories))
        {
            string normalized = file.Replace('\\', '/');
            if (normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                || normalized.Contains("/target/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (allowedExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            {
                filesToScan.Add(file);
            }
        }

        Assert.NotEmpty(filesToScan);

        foreach (string file in filesToScan)
        {
            string content = File.ReadAllText(file);
            foreach (string token in forbiddenTokens)
            {
                Assert.DoesNotContain(token, content, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void PackagesUiAndLogging_EnforceZeroTelemetryZeroAccountsAndZeroPersistentTrafficLogs()
    {
        string repoRoot = FindRepoRoot();

        // 1. Central package catalog and all .csproj files must have zero telemetry/analytics SDKs
        string[] bannedPackages =
        [
            "Sentry",
            "ApplicationInsights",
            "AppCenter",
            "OpenTelemetry",
            "Mixpanel",
            "Segment.Analytics",
            "Firebase",
        ];

        string packagesProps = File.ReadAllText(Path.Combine(repoRoot, "Directory.Packages.props"));
        foreach (string pkg in bannedPackages)
        {
            Assert.DoesNotContain(pkg, packagesProps, StringComparison.OrdinalIgnoreCase);
        }

        string srcDir = Path.Combine(repoRoot, "src");
        foreach (string csproj in Directory.EnumerateFiles(srcDir, "*.csproj", SearchOption.AllDirectories))
        {
            string xml = File.ReadAllText(csproj);
            foreach (string pkg in bannedPackages)
            {
                Assert.DoesNotContain(pkg, xml, StringComparison.OrdinalIgnoreCase);
            }
        }

        // 2. WinUI 3 desktop client UI must have zero account/login/subscription/paywall/upsell flows
        string[] bannedUiTokens =
        [
            "SignIn",
            "CreateAccount",
            "Subscription",
            "UpgradePlan",
            "Paywall",
            "Upsell",
        ];

        string clientDir = Path.Combine(srcDir, "08-Hosts", "AegisWarp.Client");
        foreach (string file in Directory.EnumerateFiles(clientDir, "*.*", SearchOption.AllDirectories))
        {
            string norm = file.Replace('\\', '/');
            if (norm.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || norm.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string ext = Path.GetExtension(file);
            if (!ext.Equals(".xaml", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string text = File.ReadAllText(file);
            foreach (string token in bannedUiTokens)
            {
                Assert.DoesNotContain(token, text, StringComparison.OrdinalIgnoreCase);
            }
        }

        // 3. Logging subsystem must remain strictly in-memory without writing persistent log files to disk
        string[] bannedLoggingDiskApis =
        [
            "File.Write",
            "File.Append",
            "StreamWriter",
            "FileStream",
        ];

        string loggingDir = Path.Combine(srcDir, "00-Shared", "AegisWarp.Logging");
        foreach (string file in Directory.EnumerateFiles(loggingDir, "*.cs", SearchOption.AllDirectories))
        {
            string norm = file.Replace('\\', '/');
            if (norm.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || norm.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string code = File.ReadAllText(file);
            foreach (string api in bannedLoggingDiskApis)
            {
                Assert.DoesNotContain(api, code, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
