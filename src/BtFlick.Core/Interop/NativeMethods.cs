using System.Runtime.InteropServices;

namespace BtFlick.Core.Interop;

/// <summary>
/// P/Invoke surface for BluetoothAPIs.h. Exported by bthprops.cpl on all
/// supported Windows versions. None of these calls require elevation.
/// </summary>
internal static class NativeMethods
{
    private const string BthPropsDll = "bthprops.cpl";

    internal const int ERROR_SUCCESS = 0;
    internal const int ERROR_NO_MORE_ITEMS = 259;

    internal const uint BLUETOOTH_SERVICE_DISABLE = 0x00;
    internal const uint BLUETOOTH_SERVICE_ENABLE = 0x01;

    internal const int BLUETOOTH_MAX_NAME_SIZE = 248;

    [StructLayout(LayoutKind.Sequential)]
    internal struct BLUETOOTH_ADDRESS
    {
        internal ulong ullLong;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct BLUETOOTH_DEVICE_INFO
    {
        internal uint dwSize;
        internal BLUETOOTH_ADDRESS Address;
        internal uint ulClassofDevice;
        [MarshalAs(UnmanagedType.Bool)] internal bool fConnected;
        [MarshalAs(UnmanagedType.Bool)] internal bool fRemembered;
        [MarshalAs(UnmanagedType.Bool)] internal bool fAuthenticated;
        internal SYSTEMTIME stLastSeen;
        internal SYSTEMTIME stLastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = BLUETOOTH_MAX_NAME_SIZE)]
        internal string szName;

        internal static BLUETOOTH_DEVICE_INFO Create()
            => new() { dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>(), szName = string.Empty };
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BLUETOOTH_DEVICE_SEARCH_PARAMS
    {
        internal uint dwSize;
        [MarshalAs(UnmanagedType.Bool)] internal bool fReturnAuthenticated;
        [MarshalAs(UnmanagedType.Bool)] internal bool fReturnRemembered;
        [MarshalAs(UnmanagedType.Bool)] internal bool fReturnUnknown;
        [MarshalAs(UnmanagedType.Bool)] internal bool fReturnConnected;
        [MarshalAs(UnmanagedType.Bool)] internal bool fIssueInquiry;
        internal byte cTimeoutMultiplier;
        internal IntPtr hRadio;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BLUETOOTH_FIND_RADIO_PARAMS
    {
        internal uint dwSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SYSTEMTIME
    {
        internal ushort wYear;
        internal ushort wMonth;
        internal ushort wDayOfWeek;
        internal ushort wDay;
        internal ushort wHour;
        internal ushort wMinute;
        internal ushort wSecond;
        internal ushort wMilliseconds;

        /// <summary>
        /// Returns null when the radio has never recorded the timestamp, which
        /// it signals with an all-zero SYSTEMTIME rather than an error.
        /// </summary>
        internal DateTimeOffset? ToDateTimeOffset()
        {
            if (wYear == 0 || wMonth == 0 || wDay == 0) return null;
            try
            {
                return new DateTimeOffset(
                    wYear, wMonth, wDay, wHour, wMinute, wSecond, wMilliseconds, TimeSpan.Zero);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }
    }

    [DllImport(BthPropsDll, SetLastError = true)]
    internal static extern IntPtr BluetoothFindFirstDevice(
        ref BLUETOOTH_DEVICE_SEARCH_PARAMS pbtsp,
        ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport(BthPropsDll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool BluetoothFindNextDevice(
        IntPtr hFind,
        ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport(BthPropsDll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool BluetoothFindDeviceClose(IntPtr hFind);

    [DllImport(BthPropsDll, SetLastError = true)]
    internal static extern uint BluetoothGetDeviceInfo(
        IntPtr hRadio,
        ref BLUETOOTH_DEVICE_INFO pbtdi);

    /// <summary>
    /// Enables or disables a single service (A2DP, hands-free, ...) on a paired
    /// device. Enabling an audio service is what Windows does when you press
    /// "Connect" in Settings. Blocking call - can take several seconds, and up
    /// to ~30s against a device that does not answer.
    /// </summary>
    [DllImport(BthPropsDll, SetLastError = true)]
    internal static extern uint BluetoothSetServiceState(
        IntPtr hRadio,
        ref BLUETOOTH_DEVICE_INFO pbtdi,
        ref Guid pGuidService,
        uint dwServiceFlags);

    [DllImport(BthPropsDll, SetLastError = true)]
    internal static extern IntPtr BluetoothFindFirstRadio(
        ref BLUETOOTH_FIND_RADIO_PARAMS pbtfrp,
        out IntPtr phRadio);

    [DllImport(BthPropsDll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool BluetoothFindNextRadio(IntPtr hFind, out IntPtr phRadio);

    [DllImport(BthPropsDll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool BluetoothFindRadioClose(IntPtr hFind);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseHandle(IntPtr hObject);
}
