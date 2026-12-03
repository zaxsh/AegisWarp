namespace AegisWarp.ProcessCommunication.Common;

public static class NamedPipeConfiguration
{
    public const string RegistryPath = @"SOFTWARE\AegisWarp\gRPC";
    public const string RegistryKey = "PipeName";
    public const string PipePrefix = "AegisWarp-";
    public const string AuthenticatedUsersSid = "S-1-5-11";
}

public static class HttpConfiguration
{
    public const string ClientProcessPath = nameof(ClientProcessPath);
    public const string ServiceProcessPath = nameof(ServiceProcessPath);
    public const string InstalledServicePath = nameof(InstalledServicePath);
    public const string ClientProcessVersion = nameof(ClientProcessVersion);
    public const string ServiceProcessVersion = nameof(ServiceProcessVersion);
    public const string InstalledServiceVersion = nameof(InstalledServiceVersion);
}
