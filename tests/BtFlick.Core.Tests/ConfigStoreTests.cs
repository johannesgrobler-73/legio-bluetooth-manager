using BtFlick.Core.Model;
using BtFlick.Core.Services;
using Xunit;

namespace BtFlick.Core.Tests;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("btflick-tests").FullName;

    private string ConfigPath => Path.Combine(_directory, "btflick.config.json");

    private static PairedDevice Device(ulong address, string name) => new()
    {
        Address = new BluetoothAddress(address),
        Name = name,
        ClassOfDevice = 0x240414
    };

    [Fact]
    public void A_missing_file_yields_defaults_rather_than_an_error()
    {
        var store = new ConfigStore(ConfigPath);
        var config = store.Load();

        Assert.Equal("Ctrl+Alt+B", config.Hotkey);
        Assert.Empty(config.Favourites);
        Assert.Null(store.LastLoadError);
    }

    [Fact]
    public void Favourites_survive_a_save_and_load()
    {
        var store = new ConfigStore(ConfigPath);
        var config = store.Load();
        config.AddFavourite(Device(0x8CA96F1BF15F, "Denon Home 350"));
        config.Hotkey = "Ctrl+Shift+K";

        Assert.True(store.Save(config));

        var reloaded = new ConfigStore(ConfigPath).Load();
        Assert.Equal("Ctrl+Shift+K", reloaded.Hotkey);
        var favourite = Assert.Single(reloaded.Favourites);
        Assert.Equal("8C:A9:6F:1B:F1:5F", favourite.Address);
        Assert.Equal("Denon Home 350", favourite.Name);
    }

    [Fact]
    public void Corrupt_json_falls_back_to_defaults_and_leaves_the_file_alone()
    {
        // A hand-edited config with a typo must not stop the tray icon appearing.
        File.WriteAllText(ConfigPath, "{ this is not json");
        var store = new ConfigStore(ConfigPath);

        var config = store.Load();

        Assert.Equal("Ctrl+Alt+B", config.Hotkey);
        Assert.NotNull(store.LastLoadError);
        Assert.Equal("{ this is not json", File.ReadAllText(ConfigPath));
    }

    [Fact]
    public void An_empty_file_is_treated_as_no_config()
    {
        File.WriteAllText(ConfigPath, "   ");
        var config = new ConfigStore(ConfigPath).Load();
        Assert.Equal("Ctrl+Alt+B", config.Hotkey);
    }

    [Fact]
    public void Saving_over_an_existing_file_replaces_it_atomically()
    {
        var store = new ConfigStore(ConfigPath);
        var config = store.Load();
        config.AddFavourite(Device(1, "First"));
        store.Save(config);

        config.RemoveFavourite(new BluetoothAddress(1));
        config.AddFavourite(Device(2, "Second"));
        Assert.True(store.Save(config));

        var reloaded = new ConfigStore(ConfigPath).Load();
        Assert.Equal("Second", Assert.Single(reloaded.Favourites).Name);
        Assert.False(File.Exists(ConfigPath + ".tmp"));
    }

    [Fact]
    public void Favourite_lookup_ignores_address_casing()
    {
        var config = new AppConfig();
        config.Favourites.Add(new FavouriteEntry { Address = "8c:a9:6f:1b:f1:5f" });

        Assert.True(config.IsFavourite(new BluetoothAddress(0x8CA96F1BF15F)));
    }

    [Fact]
    public void Adding_the_same_device_twice_is_a_no_op()
    {
        var config = new AppConfig();
        var device = Device(0x8CA96F1BF15F, "Denon Home 350");

        config.AddFavourite(device);
        config.AddFavourite(device);

        Assert.Single(config.Favourites);
    }

    [Fact]
    public void Removing_a_device_that_was_never_pinned_is_harmless()
    {
        var config = new AppConfig();
        config.RemoveFavourite(new BluetoothAddress(42));
        Assert.Empty(config.Favourites);
    }

    [Fact]
    public void AsleepAfter_never_collapses_to_zero()
    {
        // A zero or negative value in a hand-edited file would make every device
        // permanently asleep.
        Assert.Equal(TimeSpan.FromMinutes(1), new AppConfig { AsleepAfterMinutes = 0 }.AsleepAfter);
        Assert.Equal(TimeSpan.FromMinutes(1), new AppConfig { AsleepAfterMinutes = -5 }.AsleepAfter);
    }

    [Fact]
    public void The_watchdog_block_round_trips_so_Phase_4_needs_no_migration()
    {
        var store = new ConfigStore(ConfigPath);
        var config = store.Load();
        config.AddFavourite(Device(0x8CA96F1BF15F, "Denon Home 350"));
        config.Favourites[0].Watchdog = true;
        config.Watchdog.MaxAttempts = 5;
        config.Watchdog.BackoffSeconds = [5, 15, 30, 45, 60];
        store.Save(config);

        var reloaded = new ConfigStore(ConfigPath).Load();
        Assert.True(reloaded.Favourites[0].Watchdog);
        Assert.Equal(5, reloaded.Watchdog.MaxAttempts);
        Assert.Equal([5, 15, 30, 45, 60], reloaded.Watchdog.BackoffSeconds);
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); }
        catch (IOException) { /* a locked temp file must not fail the run */ }
    }
}
