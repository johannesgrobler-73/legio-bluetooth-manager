using System.Globalization;

namespace BtFlick.Core.Model;

/// <summary>
/// A 48-bit BD_ADDR. Exists mainly to join the two enumeration worlds: the
/// classic BluetoothAPIs side hands back a packed ulong, while WinRT's
/// association endpoints expose "ac:1e:2b:3c:4d:5e" strings.
/// </summary>
public readonly record struct BluetoothAddress(ulong Value)
{
    public static BluetoothAddress Empty => new(0);

    public bool IsEmpty => Value == 0;

    /// <summary>
    /// Parses the colon- or hyphen-separated form used by WinRT's
    /// System.Devices.Aep.DeviceAddress, and bare 12-digit hex.
    /// </summary>
    public static bool TryParse(string? text, out BluetoothAddress address)
    {
        address = Empty;
        if (string.IsNullOrWhiteSpace(text)) return false;

        Span<char> hex = stackalloc char[12];
        var written = 0;
        foreach (var c in text)
        {
            if (c is ':' or '-' or ' ') continue;
            if (written == 12) return false;
            if (!Uri.IsHexDigit(c)) return false;
            hex[written++] = c;
        }

        if (written != 12) return false;
        if (!ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            return false;

        address = new BluetoothAddress(value);
        return true;
    }

    /// <summary>Canonical colon-separated upper-case form.</summary>
    public override string ToString()
    {
        var b = BitConverter.GetBytes(Value);
        return string.Create(17, b, static (span, bytes) =>
        {
            // BD_ADDR is stored little-endian in the ulong: byte 5 is the MSB.
            for (var i = 0; i < 6; i++)
            {
                var hi = bytes[5 - i];
                var pos = i * 3;
                span[pos] = ToHex(hi >> 4);
                span[pos + 1] = ToHex(hi & 0xF);
                if (i < 5) span[pos + 2] = ':';
            }
        });

        static char ToHex(int nibble) => (char)(nibble < 10 ? '0' + nibble : 'A' + nibble - 10);
    }
}
