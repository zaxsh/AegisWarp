namespace AegisWarp.ProcessCommunication.Service;

public sealed record NamedPipeAuthorizationPolicy(
    string ExpectedDirectory,
    string ExpectedVersion,
    bool AllowSameDirectoryExecutables = true,
    bool EnforceVersionParity = true,
    IReadOnlyCollection<string>? AllowedExecutableFileNames = null,
    IReadOnlyCollection<string>? AllowedExactExecutablePaths = null,
    string? ServiceExecutablePath = null,
    string? InstalledServicePath = null,
    string? InstalledServiceVersion = null);
