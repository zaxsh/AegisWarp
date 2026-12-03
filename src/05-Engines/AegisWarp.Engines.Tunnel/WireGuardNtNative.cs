using System.Runtime.InteropServices;

namespace AegisWarp.Engines.Tunnel;

public static partial class WireGuardNtNative
{
    public const string LibraryName = "wireguard.dll";

    public static bool IsDriverLibraryPresent()
    {
        if (NativeLibrary.TryLoad(LibraryName, typeof(WireGuardNtNative).Assembly, null, out nint handle))
        {
            NativeLibrary.Free(handle);
            return true;
        }
        return false;
    }

    [LibraryImport(LibraryName, EntryPoint = "WireGuardCreateAdapter", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint WireGuardCreateAdapter(string name, string tunnelType, in Guid requestedGuid);

    [LibraryImport(LibraryName, EntryPoint = "WireGuardCloseAdapter", SetLastError = true)]
    public static partial void WireGuardCloseAdapter(nint adapter);

    [LibraryImport(LibraryName, EntryPoint = "WireGuardGetAdapterLUID", SetLastError = true)]
    public static partial void WireGuardGetAdapterLUID(nint adapter, out ulong luid);

    [LibraryImport(LibraryName, EntryPoint = "WireGuardSetAdapterState", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WireGuardSetAdapterState(nint adapter, uint state);
}
