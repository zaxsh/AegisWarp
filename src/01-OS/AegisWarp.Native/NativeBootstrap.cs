using System.Reflection;
using System.Runtime.InteropServices;

namespace AegisWarp.Native;

public static class SecureSddlConstants
{
    public const string SystemAndAdminDeleteOnlySddl = "O:SYG:SYD:P(A;;FA;;;SY)(A;;SD;;;BA)";
    public const string AuthenticatedUsersSid = "S-1-5-11";
}

public static partial class Kernel32Native
{
    private const uint LoadLibrarySearchDefaultDirs = 0x00001000;
    public const uint ProcessQueryLimitedInformation = 0x1000;
    public const uint AttachParentProcess = 0xFFFFFFFF;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AttachConsole(uint dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetDefaultDllDirectories(uint directoryFlags);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetNamedPipeClientProcessId(nint pipeHandle, out uint clientProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nint OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool QueryFullProcessImageName(nint processHandle, uint flags, char* exeNameBuffer, ref uint size);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateEventW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateEvent(nint eventAttributes, [MarshalAs(UnmanagedType.Bool)] bool manualReset, [MarshalAs(UnmanagedType.Bool)] bool initialState, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetEvent(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    public static void PinDefaultDllSearchPaths() => SetDefaultDllDirectories(LoadLibrarySearchDefaultDirs);

    public static unsafe bool TryGetProcessExecutablePath(uint processId, out string? executablePath)
    {
        executablePath = null;
        if (processId == 0)
        {
            return false;
        }

        nint processHandle = OpenProcess(ProcessQueryLimitedInformation, inheritHandle: false, processId);
        if (processHandle == nint.Zero)
        {
            return false;
        }

        try
        {
            const int bufferLength = 1024;
            char* buffer = stackalloc char[bufferLength];
            uint size = bufferLength;
            if (!QueryFullProcessImageName(processHandle, flags: 0, buffer, ref size) || size == 0)
            {
                return false;
            }

            executablePath = new string(buffer, 0, checked((int)size));
            return !string.IsNullOrWhiteSpace(executablePath);
        }
        finally
        {
            CloseHandle(processHandle);
        }
    }
}

public static class NativeBootstrap
{
    private static int _initialized;

    public static void Initialize(Assembly? targetAssembly = null)
    {
        if (Interlocked.CompareExchange(ref _initialized, 1, 0) == 0)
        {
            Kernel32Native.PinDefaultDllSearchPaths();
        }

        if (targetAssembly is not null)
        {
            NativeLibrary.SetDllImportResolver(targetAssembly, ResolveFromSubdirectories);
        }
    }

    public static nint ResolveFromSubdirectories(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        string baseDir = AppContext.BaseDirectory;
        string file = libraryName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? libraryName : $"{libraryName}.dll";

        string[] candidates =
        [
            Path.Combine(baseDir, file),
            Path.Combine(baseDir, "Resources", file),
            Path.Combine(baseDir, "x64", file),
        ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out nint handle))
            {
                return handle;
            }
        }

        return nint.Zero;
    }
}
