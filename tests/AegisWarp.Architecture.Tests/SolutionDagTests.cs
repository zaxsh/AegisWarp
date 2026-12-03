using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace AegisWarp.Architecture.Tests;

public sealed partial class SolutionDagTests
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

    private static int ParseLayerNumber(string repoRoot, string csprojPath)
    {
        string relative = Path.GetRelativePath(Path.Combine(repoRoot, "src"), csprojPath);
        string topFolder = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        Match match = LayerPrefixRegex().Match(topFolder);
        Assert.True(match.Success, $"Project '{csprojPath}' is not inside a 0N-* layer folder.");
        return int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Solution_HasZeroCycles_AndRespectsStrictLayerOrdering()
    {
        string repoRoot = FindRepoRoot();
        string srcDir = Path.Combine(repoRoot, "src");
        string[] csprojFiles = Directory.GetFiles(srcDir, "*.csproj", SearchOption.AllDirectories)
            .Select(Path.GetFullPath)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.Equal(33, csprojFiles.Length);

        var layerMap = csprojFiles.ToDictionary(p => p, p => ParseLayerNumber(repoRoot, p), StringComparer.OrdinalIgnoreCase);
        var dependencies = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var inDegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (string proj in csprojFiles)
        {
            dependencies[proj] = [];
            dependents[proj] = [];
            inDegree[proj] = 0;
        }

        var executableAssemblies = new List<string>();

        foreach (string proj in csprojFiles)
        {
            XDocument doc = XDocument.Load(proj);
            string projDir = Path.GetDirectoryName(proj)!;
            string projName = Path.GetFileNameWithoutExtension(proj);

            string? sdk = doc.Root?.Attribute("Sdk")?.Value;
            string? outputType = doc.Descendants("OutputType").Select(e => e.Value).FirstOrDefault();
            bool isExe = string.Equals(outputType, "Exe", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(outputType, "WinExe", StringComparison.OrdinalIgnoreCase)
                         || (string.Equals(sdk, "Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase)
                             && !string.Equals(outputType, "Library", StringComparison.OrdinalIgnoreCase));
            if (isExe)
            {
                string assemblyName = doc.Descendants("AssemblyName").Select(e => e.Value).FirstOrDefault() ?? projName;
                executableAssemblies.Add(assemblyName);
            }

            var refs = doc.Descendants("ProjectReference")
                .Select(e => e.Attribute("Include")?.Value)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => Path.GetFullPath(Path.Combine(projDir, v!)))
                .ToList();

            if (string.Equals(projName, "AegisWarp.ProcessCommunication.Contracts", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Empty(refs);
            }

            foreach (string target in refs)
            {
                Assert.True(layerMap.ContainsKey(target), $"Referenced project '{target}' from '{proj}' was not discovered under src/.");
                int fromLayer = layerMap[proj];
                int toLayer = layerMap[target];

                Assert.True(toLayer <= fromLayer, $"Layer violation: '{projName}' (Layer {fromLayer}) cannot reference '{Path.GetFileNameWithoutExtension(target)}' (Layer {toLayer}).");

                if (projName.EndsWith(".Contracts", StringComparison.OrdinalIgnoreCase))
                {
                    string targetName = Path.GetFileNameWithoutExtension(target);
                    bool allowed = targetName.EndsWith(".Contracts", StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(targetName, "AegisWarp.Common.Core", StringComparison.OrdinalIgnoreCase);
                    Assert.True(allowed, $"Contracts assembly '{projName}' cannot reference non-contract assembly '{targetName}'.");
                }

                dependencies[proj].Add(target);
                dependents[target].Add(proj);
                inDegree[proj]++;
            }
        }

        // Kahn's algorithm for cycle detection
        var queue = new Queue<string>(inDegree.Where(kvp => kvp.Value == 0).Select(kvp => kvp.Key));
        int visited = 0;
        while (queue.Count > 0)
        {
            string current = queue.Dequeue();
            visited++;
            foreach (string next in dependents[current])
            {
                inDegree[next]--;
                if (inDegree[next] == 0)
                {
                    queue.Enqueue(next);
                }
            }
        }

        Assert.Equal(csprojFiles.Length, visited);
        Assert.Equal(["AegisWarp"], executableAssemblies);
    }

    [Fact]
    public void SolutionFile_ContainsAllManagedProjectsUnderSrc()
    {
        string repoRoot = FindRepoRoot();
        string slnContent = File.ReadAllText(Path.Combine(repoRoot, "AegisWarp.sln"));
        string[] csprojFiles = Directory.GetFiles(Path.Combine(repoRoot, "src"), "*.csproj", SearchOption.AllDirectories);

        foreach (string proj in csprojFiles)
        {
            string fileName = Path.GetFileName(proj);
            Assert.Contains(fileName, slnContent, StringComparison.OrdinalIgnoreCase);
        }
    }

    [GeneratedRegex(@"^0(\d)-")]
    private static partial Regex LayerPrefixRegex();
}
