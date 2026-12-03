using System.Diagnostics;
using System.IO.Pipes;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;
using AegisWarp.ProcessCommunication.Common;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http;

namespace AegisWarp.ProcessCommunication.Service;

public sealed class NamedPipeAuthorizationMiddleware(
    RequestDelegate next,
    NamedPipeAuthorizationPolicy policy,
    IPipeClientProcessIdentifier peerIdentifier,
    IAegisLogger logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnectionNamedPipeFeature? pipeFeature = context.Features.Get<IConnectionNamedPipeFeature>();
        NamedPipeServerStream? pipeStream = pipeFeature?.NamedPipe;
        if (pipeStream is null)
        {
            RejectUnauthorized(context, clientPath: string.Empty, clientVersion: "0.0.0.0", "Missing named pipe feature on connection.");
            return;
        }

        string? rawClientPath = null;
        int clientPid = 0;
        bool resolved = false;
        var safeHandle = pipeStream.SafePipeHandle;
        bool refAdded = false;
        try
        {
            safeHandle.DangerousAddRef(ref refAdded);
            resolved = peerIdentifier.TryGetClientProcessInfo(safeHandle.DangerousGetHandle(), out clientPid, out rawClientPath);
        }
        finally
        {
            if (refAdded)
            {
                safeHandle.DangerousRelease();
            }
        }

        if (!resolved || string.IsNullOrWhiteSpace(rawClientPath))
        {
            RejectUnauthorized(context, clientPath: string.Empty, clientVersion: "0.0.0.0", "Unable to resolve connecting peer executable via GetNamedPipeClientProcessId.");
            return;
        }

        string clientFullPath = Path.GetFullPath(rawClientPath);
        string clientDir = Path.GetDirectoryName(clientFullPath) ?? string.Empty;
        string clientFileName = Path.GetFileName(clientFullPath);
        string clientVersion = ReadFileVersion(clientFullPath);

        if (!IsPathAuthorized(clientFullPath, clientDir, clientFileName))
        {
            RejectUnauthorized(context, clientFullPath, clientVersion, $"Unauthorized client path (PID {clientPid}): {clientFullPath}");
            return;
        }

        if (policy.EnforceVersionParity &&
            !string.Equals(clientVersion, policy.ExpectedVersion, StringComparison.OrdinalIgnoreCase))
        {
            RejectUnauthorized(context, clientFullPath, clientVersion, $"Client version mismatch (PID {clientPid}): client={clientVersion}, expected={policy.ExpectedVersion}");
            return;
        }

        await next(context);
    }

    private bool IsPathAuthorized(string clientFullPath, string clientDir, string clientFileName)
    {
        if (policy.AllowedExactExecutablePaths is { Count: > 0 } exactPaths &&
            exactPaths.Any(p => string.Equals(Path.GetFullPath(p), clientFullPath, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (!policy.AllowSameDirectoryExecutables || string.IsNullOrWhiteSpace(policy.ExpectedDirectory))
        {
            return false;
        }

        string normalizedExpectedDir = Path.GetFullPath(policy.ExpectedDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string normalizedClientDir = clientDir
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (!string.Equals(normalizedClientDir, normalizedExpectedDir, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (policy.AllowedExecutableFileNames is { Count: > 0 } allowedNames)
        {
            return allowedNames.Any(name => string.Equals(name, clientFileName, StringComparison.OrdinalIgnoreCase));
        }

        return true;
    }

    private void RejectUnauthorized(HttpContext context, string clientPath, string clientVersion, string reason)
    {
        logger.Warn("IPC.Auth", reason);

        string servicePath = policy.ServiceExecutablePath ?? Environment.ProcessPath ?? string.Empty;
        string installedPath = policy.InstalledServicePath ?? servicePath;
        string installedVersion = policy.InstalledServiceVersion ?? policy.ExpectedVersion;

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers[HttpConfiguration.ClientProcessPath] = clientPath;
        context.Response.Headers[HttpConfiguration.ServiceProcessPath] = servicePath;
        context.Response.Headers[HttpConfiguration.InstalledServicePath] = installedPath;
        context.Response.Headers[HttpConfiguration.ClientProcessVersion] = clientVersion;
        context.Response.Headers[HttpConfiguration.ServiceProcessVersion] = policy.ExpectedVersion;
        context.Response.Headers[HttpConfiguration.InstalledServiceVersion] = installedVersion;
    }

    private static string ReadFileVersion(string executablePath)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(executablePath).FileVersion ?? "0.0.0.0";
        }
        catch (FileNotFoundException)
        {
            return "0.0.0.0";
        }
    }
}
