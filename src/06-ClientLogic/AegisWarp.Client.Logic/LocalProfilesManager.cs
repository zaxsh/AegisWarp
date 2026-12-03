using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Configurations;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Logging.Contracts;
using AegisWarp.Serialization.Contracts;

namespace AegisWarp.Client.Logic;

public sealed class LocalProfilesManager : IProfilesManager
{
    private readonly IJsonSerializer _serializer;
    private readonly IAegisLogger _logger;
    private readonly string _profilesFilePath;
    private readonly object _sync = new();
    private List<ConnectionProfile> _customProfiles = [];

    public LocalProfilesManager(IJsonSerializer serializer, IAegisLogger logger)
        : this(
            serializer,
            logger,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AegisWarp", "profiles.json"))
    {
    }

    public LocalProfilesManager(IJsonSerializer serializer, IAegisLogger logger, string profilesFilePath)
    {
        _serializer = serializer;
        _logger = logger;
        _profilesFilePath = profilesFilePath;
        LoadCustomProfilesSafe();
    }

    public IReadOnlyList<ConnectionProfile> GetProfiles()
    {
        IReadOnlyList<ConnectionProfile> builtIn = BuiltInProfilesProvider.GetBuiltInProfiles();
        lock (_sync)
        {
            var combined = new List<ConnectionProfile>(builtIn.Count + _customProfiles.Count);
            combined.AddRange(builtIn);
            combined.AddRange(_customProfiles);
            return combined;
        }
    }

    public async Task SaveCustomProfileAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.IsBuiltIn)
        {
            throw new InvalidOperationException("Cannot overwrite built-in AegisWarp profiles.");
        }

        string id = string.IsNullOrWhiteSpace(profile.Id) ? $"custom-{Guid.NewGuid():N}" : profile.Id.Trim();
        ConnectionProfile sanitized = profile with { Id = id, IsBuiltIn = false };

        string json;
        lock (_sync)
        {
            int idx = _customProfiles.FindIndex(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _customProfiles[idx] = sanitized;
            }
            else
            {
                _customProfiles.Add(sanitized);
            }

            json = _serializer.Serialize(_customProfiles);
        }

        await WriteFileAsync(json, ct);
        _logger.Info("Profiles", $"Saved custom profile '{sanitized.Name}' ({sanitized.Id}).");
    }

    public async Task DeleteCustomProfileAsync(string profileId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return;
        }

        bool isBuiltIn = BuiltInProfilesProvider.GetBuiltInProfiles()
            .Any(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
        if (isBuiltIn)
        {
            throw new InvalidOperationException($"Built-in profile '{profileId}' cannot be deleted.");
        }

        string? json = null;
        lock (_sync)
        {
            int removed = _customProfiles.RemoveAll(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                json = _serializer.Serialize(_customProfiles);
            }
        }

        if (json is not null)
        {
            await WriteFileAsync(json, ct);
            _logger.Info("Profiles", $"Deleted custom profile '{profileId}'.");
        }
    }

    private void LoadCustomProfilesSafe()
    {
        try
        {
            if (!File.Exists(_profilesFilePath))
            {
                return;
            }

            string json = File.ReadAllText(_profilesFilePath);
            List<ConnectionProfile>? loaded = _serializer.Deserialize<List<ConnectionProfile>>(json);
            if (loaded is not null)
            {
                _customProfiles = loaded.Where(p => !p.IsBuiltIn).ToList();
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("Profiles", $"Failed loading custom profiles: {ex.Message}");
        }
    }

    private async Task WriteFileAsync(string json, CancellationToken ct)
    {
        string? dir = Path.GetDirectoryName(_profilesFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
        await File.WriteAllTextAsync(_profilesFilePath, json, ct);
    }
}
