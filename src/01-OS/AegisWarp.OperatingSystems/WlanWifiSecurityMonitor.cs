using System.Runtime.InteropServices;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;

namespace AegisWarp.OperatingSystems;

public static class WifiSecurityClassifier
{
    public static bool IsUnsecured(string? authAlgorithm, string? cipherAlgorithm)
    {
        string auth = authAlgorithm?.Trim() ?? string.Empty;
        string cipher = cipherAlgorithm?.Trim() ?? string.Empty;

        if (string.IsNullOrEmpty(auth))
        {
            return false;
        }

        if (auth.Equals("Open", StringComparison.OrdinalIgnoreCase)
            || auth.Equals("None", StringComparison.OrdinalIgnoreCase)
            || auth.Equals("80211_OPEN", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return cipher.Equals("None", StringComparison.OrdinalIgnoreCase)
               || cipher.Equals("WEP", StringComparison.OrdinalIgnoreCase)
               || cipher.Equals("WEP40", StringComparison.OrdinalIgnoreCase)
               || cipher.Equals("WEP104", StringComparison.OrdinalIgnoreCase);
    }
}

public sealed partial class WlanWifiSecurityMonitor(IAegisLogger logger) : IWifiSecurityMonitor
{
    public event EventHandler<WifiSecuritySnapshot>? WifiSecurityChanged;

    public WifiSecuritySnapshot GetCurrentStatus()
    {
        nint clientHandle = nint.Zero;
        nint listPtr = nint.Zero;
        try
        {
            uint openStatus = WlanOpenHandle(2, nint.Zero, out _, out clientHandle);
            if (openStatus != 0 || clientHandle == nint.Zero)
            {
                return new WifiSecuritySnapshot(false, string.Empty, "Unknown", "Unknown", false);
            }

            uint enumStatus = WlanEnumInterfaces(clientHandle, nint.Zero, out listPtr);
            if (enumStatus != 0 || listPtr == nint.Zero)
            {
                return new WifiSecuritySnapshot(false, string.Empty, "Unknown", "Unknown", false);
            }

            int count = Marshal.ReadInt32(listPtr);
            if (count <= 0)
            {
                return new WifiSecuritySnapshot(false, string.Empty, "Unknown", "Unknown", false);
            }

            // Read first interface GUID (offset 8 in WLAN_INTERFACE_INFO_LIST -> WLAN_INTERFACE_INFO.InterfaceGuid)
            Guid interfaceGuid = Marshal.PtrToStructure<Guid>(listPtr + 8);
            const uint WlanIntfOpcodeCurrentConnection = 7;
            uint queryStatus = WlanQueryInterface(
                clientHandle,
                in interfaceGuid,
                WlanIntfOpcodeCurrentConnection,
                nint.Zero,
                out uint dataSize,
                out nint dataPtr,
                out _);

            if (queryStatus != 0 || dataPtr == nint.Zero || dataSize < 512)
            {
                return new WifiSecuritySnapshot(false, string.Empty, "Unknown", "Unknown", false);
            }

            try
            {
                WlanConnectionAttributes attrs = Marshal.PtrToStructure<WlanConnectionAttributes>(dataPtr);
                if (attrs.isState != 1) // 1 == wlan_interface_state_connected
                {
                    return new WifiSecuritySnapshot(false, string.Empty, "Unknown", "Unknown", false);
                }

                string ssid = attrs.wlanAssociationAttributes.dot11Ssid.GetSsidString();
                string auth = FormatAuthAlgorithm(attrs.wlanSecurityAttributes.dot11AuthAlgorithm);
                string cipher = FormatCipherAlgorithm(attrs.wlanSecurityAttributes.dot11CipherAlgorithm);
                bool isUnsecured = !attrs.wlanSecurityAttributes.bSecurityEnabled
                                   || WifiSecurityClassifier.IsUnsecured(auth, cipher);

                var snapshot = new WifiSecuritySnapshot(true, ssid, auth, cipher, isUnsecured);
                WifiSecurityChanged?.Invoke(this, snapshot);
                return snapshot;
            }
            finally
            {
                WlanFreeMemory(dataPtr);
            }
        }
        catch (Exception ex)
        {
            logger.Warn("WifiMonitor", $"WLAN inspection unavailable ({ex.GetType().Name}).");
            return new WifiSecuritySnapshot(false, string.Empty, "Unknown", "Unknown", false);
        }
        finally
        {
            if (listPtr != nint.Zero)
            {
                WlanFreeMemory(listPtr);
            }
            if (clientHandle != nint.Zero)
            {
                WlanCloseHandle(clientHandle, nint.Zero);
            }
        }
    }

    private static string FormatAuthAlgorithm(uint auth) => auth switch
    {
        1 => "Open",
        2 => "SharedKey",
        3 => "WPA",
        4 => "WPA-PSK",
        5 => "WPA-None",
        6 => "WPA2",
        7 => "WPA2-PSK",
        8 => "WPA3",
        9 => "WPA3-SAE",
        10 => "OWE",
        _ => $"Auth({auth})",
    };

    private static string FormatCipherAlgorithm(uint cipher) => cipher switch
    {
        0 => "None",
        1 => "WEP40",
        2 => "TKIP",
        4 => "CCMP-AES",
        5 => "WEP104",
        0x100 => "WEP",
        _ => $"Cipher({cipher})",
    };

    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanOpenHandle(uint dwClientVersion, nint pReserved, out uint pdwNegotiatedVersion, out nint phClientHandle);

    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanCloseHandle(nint hClientHandle, nint pReserved);

    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanEnumInterfaces(nint hClientHandle, nint pReserved, out nint ppInterfaceList);

    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanQueryInterface(nint hClientHandle, in Guid pInterfaceGuid, uint opCode, nint pReserved, out uint pdwDataSize, out nint ppData, out uint pWlanOpcodeValueType);

    [LibraryImport("wlanapi.dll")]
    private static partial void WlanFreeMemory(nint pMemory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanConnectionAttributes
    {
        public uint isState;
        public uint wlanConnectionMode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strProfileName;
        public WlanAssociationAttributes wlanAssociationAttributes;
        public WlanSecurityAttributes wlanSecurityAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Dot11Ssid
    {
        public uint uSSIDLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] ucSSID;

        public readonly string GetSsidString()
        {
            if (ucSSID is null || uSSIDLength == 0)
            {
                return string.Empty;
            }
            int len = (int)Math.Min(uSSIDLength, 32);
            return System.Text.Encoding.UTF8.GetString(ucSSID, 0, len);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanAssociationAttributes
    {
        public Dot11Ssid dot11Ssid;
        public uint dot11BssType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] dot11Bssid;
        public uint dot11PhyType;
        public uint uDot11PhyIndex;
        public uint wlanSignalQuality;
        public uint ulRxRate;
        public uint ulTxRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanSecurityAttributes
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool bSecurityEnabled;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bOneXEnabled;
        public uint dot11AuthAlgorithm;
        public uint dot11CipherAlgorithm;
    }
}
