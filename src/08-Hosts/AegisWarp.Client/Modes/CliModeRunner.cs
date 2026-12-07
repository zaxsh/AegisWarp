using AegisWarp.Common.Core;
using AegisWarp.Logging;
using AegisWarp.Native;
using AegisWarp.OperatingSystems;
using AegisWarp.OperatingSystems.Contracts;
using AegisWarp.ProcessCommunication.Client;
using AegisWarp.ProcessCommunication.Common;
using AegisWarp.ProcessCommunication.Contracts;
using AegisWarp.Serialization.Json;
using Grpc.Core;
using Microsoft.Win32;
using ProtoBuf.Grpc;

namespace AegisWarp.Client.Modes;

internal static class CliModeRunner
{
    public static async Task<int> RunAsync(string[] args)
    {
        ConsoleAttachHelper.AttachParentConsoleIfInteractive();

        // Help is a successful invocation: `--cli --help`, `--cli -h` and `--cli <cmd> --help`
        // print the usage text and exit 0. It must be handled before any pipe connection work.
        if (IsHelpRequest(args))
        {
            PrintUsage();
            return 0;
        }

        NativeBootstrap.Initialize(typeof(NativeBootstrap).Assembly);

        try
        {
            if (!TryParseArgs(args, out CliOptions? options, out string? parseError) || options is null)
            {
                if (!string.IsNullOrWhiteSpace(parseError))
                {
                    await Console.Error.WriteLineAsync(parseError);
                }

                PrintUsage();
                return 2;
            }

            IPipeNameStore pipeStore = string.IsNullOrWhiteSpace(options.ExplicitPipeName)
                ? new RegistryPipeNameStore(options.Hive)
                : new InMemoryPipeNameStore(options.ExplicitPipeName);

            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(options.TimeoutSeconds));
            await using var client = new AegisGrpcClient(pipeStore, TimeSpan.FromSeconds(options.TimeoutSeconds));

            // The kernel service runs as LocalSystem and cannot write the signed-on user's
            // HKCU WinINET proxy, so the user-context CLI applies it itself. Without this,
            // browsers keep talking to the internet directly (ProxyEnable=0). It is reverted
            // when the command finishes unless --keep-system-proxy was requested.
            ISystemProxyManager? systemProxy = options.SkipSystemProxy
                ? null
                : new WindowsSystemProxyManager(new SystemTextJsonSerializer(), new InMemoryRingLogger(200));

            PeerAuthorizationFailureInfo? authFailure = null;
            client.ResponseHandler.UnauthorizedResponseReceived += (_, info) => authFailure = info;

            try
            {
                try
                {
                    return await ExecuteCommandAsync(client, options, systemProxy, timeoutCts.Token);
                }
                catch (RpcException ex) when (ex.StatusCode == StatusCode.Unauthenticated || authFailure is not null)
                {
                    await Console.Error.WriteLineAsync("401 Unauthorized: Peer process authorization failed.");
                    if (authFailure is not null)
                    {
                        await Console.Error.WriteLineAsync($"  ClientPath:     {authFailure.ClientProcessPath}");
                        await Console.Error.WriteLineAsync($"  ServicePath:    {authFailure.ServiceProcessPath}");
                        await Console.Error.WriteLineAsync($"  ClientVersion:  {authFailure.ClientVersion}");
                        await Console.Error.WriteLineAsync($"  ServiceVersion: {authFailure.ServiceVersion}");
                        await Console.Error.WriteLineAsync($"  ClientOutdated: {authFailure.IsClientOutdated}");
                    }

                    return 4;
                }
                catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or OperationCanceledException or RpcException)
                {
                    await Console.Error.WriteLineAsync($"Pipe connection failed: {ex.Message}");
                    return 3;
                }
                catch (Exception ex)
                {
                    await Console.Error.WriteLineAsync($"Unexpected error: {ex}");
                    return 1;
                }
            }
            finally
            {
                if (systemProxy is not null && systemProxy.IsProxyActive && !options.KeepSystemProxy)
                {
                    try
                    {
                        await systemProxy.RestoreOriginalProxyAsync();
                    }
                    catch (Exception)
                    {
                        // Leaving the machine clean is best-effort; --restore-internet is the fallback.
                    }
                }
            }
        }
        finally
        {
            await Console.Out.FlushAsync();
            await Console.Error.FlushAsync();
        }
    }

    private static async Task<int> ExecuteCommandAsync(AegisGrpcClient client, CliOptions options, ISystemProxyManager? systemProxy, CancellationToken ct)
    {
        switch (options.Command)
        {
            case "status":
            {
                using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                await foreach (ProtectionStateIpcEntity state in client.Streams.StreamProtectionStateAsync(new CallOptions(cancellationToken: streamCts.Token)))
                {
                    PrintState(state);
                    streamCts.Cancel();
                    break;
                }

                return 0;
            }

            case "watch":
            {
                int received = 0;
                using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                await foreach (ProtectionStateIpcEntity state in client.Streams.StreamProtectionStateAsync(new CallOptions(cancellationToken: streamCts.Token)))
                {
                    PrintState(state);
                    received++;
                    if (options.WatchCount > 0 && received >= options.WatchCount)
                    {
                        streamCts.Cancel();
                        break;
                    }
                }

                return 0;
            }

            case "connect":
            {
                using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var watchReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                int localProxyPort = 0;
                Task watchTask = Task.Run(async () =>
                {
                    try
                    {
                        await foreach (ProtectionStateIpcEntity state in client.Streams.StreamProtectionStateAsync(new CallOptions(cancellationToken: streamCts.Token)))
                        {
                            PrintState(state);
                            watchReady.TrySetResult();
                            if (state.LocalProxyPort > 0)
                            {
                                localProxyPort = state.LocalProxyPort;
                            }
                            if (state.Status == TunnelStatusIpc.Connected ||
                                (state.Status == TunnelStatusIpc.Disconnected && state.ErrorCode != 0))
                            {
                                streamCts.Cancel();
                                break;
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }, CancellationToken.None);

                await Task.WhenAny(watchReady.Task, Task.Delay(250, ct));

                await client.Control.ConnectAsync(new ConnectRequestIpcEntity
                {
                    RetryId = Guid.NewGuid(),
                    Settings = new MainSettingsIpcEntity
                    {
                        Mode = options.Mode,
                        PreferredProtocol = options.Protocol,
                        NetShieldLevel = (int)options.NetShield,
                        KillSwitchMode = options.KillSwitchMode,
                        AutoReconnect = options.AutoReconnect,
                        AutoReconnectMaxAttempts = options.AutoReconnectMaxAttempts,
                        AutoReconnectDelaySeconds = options.AutoReconnectDelaySeconds,
                    },
                }, new CallOptions(cancellationToken: ct));

                await watchTask;

                if (systemProxy is not null && localProxyPort > 0)
                {
                    await systemProxy.ApplyLocalProxyAsync("127.0.0.1", localProxyPort, ct);
                    Console.WriteLine($"SystemProxy=127.0.0.1:{localProxyPort} (user HKCU WinINET)");
                }

                return 0;
            }

            case "disconnect":
            {
                await client.Control.DisconnectAsync(new DisconnectRequestIpcEntity
                {
                    RetryId = Guid.NewGuid(),
                    KeepPermanentKillSwitch = options.KeepPermanentKillSwitch,
                }, new CallOptions(cancellationToken: ct));
                Console.WriteLine("Disconnected.");
                return 0;
            }

            case "mode":
            {
                await client.Control.SetOperatingModeAsync(new SetOperatingModeRequestIpcEntity
                {
                    Mode = options.Mode,
                }, new CallOptions(cancellationToken: ct));
                Console.WriteLine($"Operating mode set to {options.Mode}.");
                return 0;
            }

            case "override":
            {
                await client.Control.SetDomainOverrideAsync(new DomainOverrideRequestIpcEntity
                {
                    Domain = options.OverrideDomain!,
                    Override = options.DomainOverride,
                }, new CallOptions(cancellationToken: ct));
                Console.WriteLine($"Domain override set: {options.OverrideDomain} -> {options.DomainOverride}");
                return 0;
            }

            case "traffic":
            {
                NetworkTrafficIpcEntity traffic = await client.Control.GetNetworkTrafficAsync(new CallOptions(cancellationToken: ct));
                Console.WriteLine($"Traffic: Rx={traffic.BytesDownloaded} Tx={traffic.BytesUploaded} Utc={traffic.UtcTimestamp:O}");
                return 0;
            }

            case "restore":
            {
                await client.Control.RestoreNetworkAsync(new RestoreNetworkRequestIpcEntity
                {
                    RetryId = Guid.NewGuid(),
                    RemovePermanentKillSwitch = options.RemovePermanentKillSwitch,
                }, new CallOptions(cancellationToken: ct));
                Console.WriteLine("Network state restored.");
                return 0;
            }

            default:
                return 2;
        }
    }

    private static void PrintState(ProtectionStateIpcEntity state)
    {
        string reconnect = state.ReconnectAttempt > 0 ? $" Reconnect={state.ReconnectAttempt}" : string.Empty;
        if (state.ReconnectNextAttemptUtc is { } next)
        {
            double remaining = (next - DateTime.UtcNow).TotalSeconds;
            reconnect += remaining > 0 ? $" RetryIn={remaining:0.#}s" : " RetryIn=0s";
        }

        Console.WriteLine(
            $"State={state.Status} Mode={state.Mode} Protocol={state.ActiveProtocol} Endpoint={state.EndpointIp}:{state.EndpointPort} Mtu={state.NegotiatedMtu} NetworkBlocked={state.NetworkBlocked} Error={state.ErrorCode}{reconnect}");
        if (!string.IsNullOrWhiteSpace(state.ErrorMessage))
        {
            Console.WriteLine($"  ErrorDetail={state.ErrorMessage}");
        }
    }

    private static bool IsHelpRequest(string[] args)
        => args.Any(arg => string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, "help", StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, "/?", StringComparison.OrdinalIgnoreCase));

    private static bool TryParseArgs(string[] args, out CliOptions? options, out string? error)
    {
        options = null;
        error = null;

        string? pipe = null;
        RegistryHive hive = RegistryHive.LocalMachine;
        int timeoutSeconds = 15;
        OperatingModeIpc mode = OperatingModeIpc.SmartHybrid;
        TransportProtocolIpc protocol = TransportProtocolIpc.Auto;
        NetShieldLevel netShield = NetShieldLevel.MalwareAdsAndTrackers;
        KillSwitchModeIpc killSwitchMode = KillSwitchModeIpc.Off;
        bool keepPermanentKs = false;
        bool removePermanentKs = true;
        bool skipSystemProxy = false;
        bool keepSystemProxy = false;
        bool autoReconnect = true;
        int autoReconnectMaxAttempts = 0;
        int autoReconnectDelaySeconds = 15;
        int watchCount = 0;

        var positional = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--pipe":
                    if (i + 1 >= args.Length) { error = "Missing value for --pipe."; return false; }
                    pipe = args[++i];
                    break;
                case "--hive":
                    if (i + 1 >= args.Length) { error = "Missing value for --hive."; return false; }
                    string hiveArg = args[++i];
                    if (string.Equals(hiveArg, "hkcu", StringComparison.OrdinalIgnoreCase)) hive = RegistryHive.CurrentUser;
                    else if (string.Equals(hiveArg, "hklm", StringComparison.OrdinalIgnoreCase)) hive = RegistryHive.LocalMachine;
                    else { error = $"Invalid hive '{hiveArg}'. Use hklm or hkcu."; return false; }
                    break;
                case "--timeout":
                    if (i + 1 >= args.Length || !int.TryParse(args[++i], out timeoutSeconds) || timeoutSeconds <= 0)
                    {
                        error = "Invalid --timeout value.";
                        return false;
                    }
                    break;
                case "--mode":
                    if (i + 1 >= args.Length || !Enum.TryParse(args[++i], ignoreCase: true, out mode))
                    {
                        error = "Invalid --mode value.";
                        return false;
                    }
                    break;
                case "--protocol":
                    if (i + 1 >= args.Length || !Enum.TryParse(args[++i], ignoreCase: true, out protocol))
                    {
                        error = "Invalid --protocol value.";
                        return false;
                    }
                    break;
                case "--netshield":
                    if (i + 1 >= args.Length || !Enum.TryParse(args[++i], ignoreCase: true, out netShield))
                    {
                        error = "Invalid --netshield value.";
                        return false;
                    }
                    break;
                case "--killswitch":
                    if (i + 1 >= args.Length || !Enum.TryParse(args[++i], ignoreCase: true, out killSwitchMode))
                    {
                        error = "Invalid --killswitch value.";
                        return false;
                    }
                    break;
                case "--count":
                    if (i + 1 >= args.Length || !int.TryParse(args[++i], out watchCount) || watchCount < 0)
                    {
                        error = "Invalid --count value.";
                        return false;
                    }
                    break;
                case "--no-auto-reconnect":
                    autoReconnect = false;
                    break;
                case "--auto-reconnect-attempts":
                    if (i + 1 >= args.Length || !int.TryParse(args[++i], out autoReconnectMaxAttempts) || autoReconnectMaxAttempts < 0 || autoReconnectMaxAttempts > 20)
                    {
                        error = "Invalid --auto-reconnect-attempts value (0 = unlimited, 1-20 = bounded).";
                        return false;
                    }
                    break;
                case "--auto-reconnect-delay":
                    if (i + 1 >= args.Length || !int.TryParse(args[++i], out autoReconnectDelaySeconds) || autoReconnectDelaySeconds < 0 || autoReconnectDelaySeconds > 60)
                    {
                        error = "Invalid --auto-reconnect-delay value (0-60 seconds).";
                        return false;
                    }
                    break;
                case "--keep-permanent-ks":
                    keepPermanentKs = true;
                    break;
                case "--remove-permanent-ks":
                    removePermanentKs = true;
                    break;
                case "--no-system-proxy":
                    skipSystemProxy = true;
                    break;
                case "--keep-system-proxy":
                    keepSystemProxy = true;
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        error = $"Unknown flag '{arg}'.";
                        return false;
                    }
                    positional.Add(arg);
                    break;
            }
        }

        if (positional.Count == 0)
        {
            error = "No command specified.";
            return false;
        }

        string cmd = positional[0].ToLowerInvariant();
        string? overrideDomain = null;
        DomainRouteOverrideIpc domainOverride = DomainRouteOverrideIpc.Auto;

        if (cmd == "mode")
        {
            if (positional.Count < 2 || !Enum.TryParse(positional[1], ignoreCase: true, out mode))
            {
                error = "Usage: mode <SmartHybrid|ZeroVpnIpAccelerator|FullAnycastPrivacy>";
                return false;
            }
        }
        else if (cmd == "override")
        {
            if (positional.Count < 3 || !Enum.TryParse(positional[2], ignoreCase: true, out domainOverride))
            {
                error = "Usage: override <domain> <Auto|Direct|DpiBypass|AnycastTunnel>";
                return false;
            }

            overrideDomain = positional[1];
        }
        else if (cmd is not ("status" or "connect" or "disconnect" or "watch" or "traffic" or "restore"))
        {
            error = $"Unknown command '{cmd}'.";
            return false;
        }

        options = new CliOptions(
            cmd,
            pipe,
            hive,
            timeoutSeconds,
            mode,
            protocol,
            netShield,
            killSwitchMode,
            keepPermanentKs,
            removePermanentKs,
            skipSystemProxy,
            keepSystemProxy,
            autoReconnect,
            autoReconnectMaxAttempts,
            autoReconnectDelaySeconds,
            watchCount,
            overrideDomain,
            domainOverride);
        return true;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("AegisWarp --cli <command> [--pipe <name>] [--hive <hklm|hkcu>] [--timeout <sec>] [--netshield <level>] [--killswitch <Off|Dynamic|Permanent>]");
        Console.WriteLine("  status | connect | disconnect | watch | mode <Mode> | override <domain> <Override> | traffic | restore");
        Console.WriteLine("  [--no-system-proxy] do not apply the user HKCU WinINET proxy while connected");
        Console.WriteLine("  [--keep-system-proxy] leave the user HKCU WinINET proxy in place after the command exits");
        Console.WriteLine("  [--no-auto-reconnect] do not retry automatically when the connection fails");
        Console.WriteLine("  [--auto-reconnect-attempts <0=unlimited|1-20>] [--auto-reconnect-delay <0-60 sec>] automatic reconnect tuning for 'connect' (defaults: unlimited, 15 sec)");
    }

    private sealed record CliOptions(
        string Command,
        string? ExplicitPipeName,
        RegistryHive Hive,
        int TimeoutSeconds,
        OperatingModeIpc Mode,
        TransportProtocolIpc Protocol,
        NetShieldLevel NetShield,
        KillSwitchModeIpc KillSwitchMode,
        bool KeepPermanentKillSwitch,
        bool RemovePermanentKillSwitch,
        bool SkipSystemProxy,
        bool KeepSystemProxy,
        bool AutoReconnect,
        int AutoReconnectMaxAttempts,
        int AutoReconnectDelaySeconds,
        int WatchCount,
        string? OverrideDomain,
        DomainRouteOverrideIpc DomainOverride);
}
