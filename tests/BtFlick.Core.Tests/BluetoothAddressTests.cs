using BtFlick.Core.Model;
using Xunit;

namespace BtFlick.Core.Tests;

public class BluetoothAddressTests
{
    [Theory]
    [InlineData("8C:A9:6F:1B:F1:5F")]
    [InlineData("8c:a9:6f:1b:f1:5f")]
    [InlineData("8C-A9-6F-1B-F1-5F")]
    [InlineData("8CA96F1BF15F")]
    public void TryParse_accepts_the_forms_WinRT_and_users_produce(string text)
    {
        Assert.True(BluetoothAddress.TryParse(text, out var address));
        Assert.Equal("8C:A9:6F:1B:F1:5F", address.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("8C:A9:6F:1B:F1")]        // too short
    [InlineData("8C:A9:6F:1B:F1:5F:00")]  // too long
    [InlineData("8C:A9:6F:1B:F1:ZZ")]     // not hex
    public void TryParse_rejects_malformed_input(string? text)
    {
        Assert.False(BluetoothAddress.TryParse(text, out var address));
        Assert.True(address.IsEmpty);
    }

    [Fact]
    public void ToString_orders_bytes_the_way_the_radio_reports_them()
    {
        // The BD_ADDR is packed little-endian into the ulong, so the most
        // significant byte prints first. Getting this backwards would silently
        // break the join between the AEP watcher and the paired-device cache.
        var address = new BluetoothAddress(0x8CA96F1BF15F);
        Assert.Equal("8C:A9:6F:1B:F1:5F", address.ToString());
    }

    [Fact]
    public void Round_trips_through_parse_and_format()
    {
        BluetoothAddress.TryParse("00:1A:7D:DA:71:13", out var parsed);
        Assert.True(BluetoothAddress.TryParse(parsed.ToString(), out var again));
        Assert.Equal(parsed, again);
    }

    [Fact]
    public void Empty_address_is_recognised()
    {
        Assert.True(BluetoothAddress.Empty.IsEmpty);
        Assert.False(new BluetoothAddress(1).IsEmpty);
    }
}
