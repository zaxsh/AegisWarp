using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Logging.Contracts;
using AegisWarp.Serialization.Contracts;

namespace AegisWarp.Client.Logic;

public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly IJsonSerializer _serializer;
    private readonly ISettingsConflictResolver _conflictResolver;
    private readonly IEventMessageSender _messageSender;
    private readonly IAegisLogger _logger;
    private readonly string _settingsFilePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private AegisSettings _current = new();

    public JsonSettingsStore(
        IJsonSerializer serializer,
        ISettingsConflictResolver conflictResolver,
        IEventMessageSender messageSender,
        IAegisLogger logger)
        : this(
            serializer,
            conflictResolver,
            messageSender,
            logger,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AegisWarp", "settings.json"))
    {
    }

    public JsonSettingsStore(
        IJsonSerializer serializer,
        ISettingsConflictResolver conflictResolver,
        IEventMessageSender messageSender,
        IAegisLogger logger,
        string settingsFilePath)
    {
        _serializer = serializer;
        _conflictResolver = conflictResolver;
        _messageSender = messageSender;
        _logger = logger;
        _settingsFilePath = settingsFilePath;
    }

    public AegisSettings Current => Volatile.Read(ref _current);

    public async Task LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                return;
            }

            string json = await File.ReadAllTextAsync(_settingsFilePath, ct);
            AegisSettings? loaded = _serializer.Deserialize<AegisSettings>(json);
            if (loaded is not null)
            {
                AegisSettings resolved = _conflictResolver.ResolveConflicts(loaded);
                Volatile.Write(ref _current, resolved);
                _messageSender.Send(new SettingsChangedMessage(resolved));
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("SettingsStore", $"Failed loading settings from '{_settingsFilePath}': {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AegisSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _gate.WaitAsync(ct);
        try
        {
            AegisSettings resolved = _conflictResolver.ResolveConflicts(settings);
            string? dir = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = _serializer.Serialize(resolved);
            await File.WriteAllTextAsync(_settingsFilePath, json, ct);

            Volatile.Write(ref _current, resolved);
            _messageSender.Send(new SettingsChangedMessage(resolved));
            _logger.Info("SettingsStore", $"Saved settings (Mode={resolved.Mode}, NetShield={resolved.NetShield}, KillSwitch={resolved.KillSwitch}).");
        }
        finally
        {
            _gate.Release();
        }
    }
}
