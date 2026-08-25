using System.Text.Json;
using BtFlick.Core.Model;

namespace BtFlick.Core.Services;

/// <summary>
/// Loads and saves the JSON config next to the exe. Never throws on a bad or
/// missing file - a corrupted config must not stop the tray icon appearing.
/// </summary>
public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();

    public ConfigStore(string? path = null)
        => Path = path ?? System.IO.Path.Combine(AppContext.BaseDirectory, "btflick.config.json");

    public string Path { get; }

    /// <summary>Set when the last load hit an unreadable file, for the UI to surface.</summary>
    public string? LastLoadError { get; private set; }

    public AppConfig Load()
    {
        lock (_gate)
        {
            LastLoadError = null;
            try
            {
                if (!File.Exists(Path)) return new AppConfig();
                var json = File.ReadAllText(Path);
                if (string.IsNullOrWhiteSpace(json)) return new AppConfig();
                return JsonSerializer.Deserialize<AppConfig>(json, SerializerOptions) ?? new AppConfig();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // Fall back to defaults rather than refusing to start. The old
                // file is left alone so the user can repair it by hand.
                LastLoadError = ex.Message;
                return new AppConfig();
            }
        }
    }

    /// <summary>
    /// Writes via a temp file and replace, so a crash mid-write cannot leave a
    /// half-written config behind. Returns false if the write failed.
    /// </summary>
    public bool Save(AppConfig config)
    {
        lock (_gate)
        {
            try
            {
                var directory = System.IO.Path.GetDirectoryName(Path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                var temp = Path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(config, SerializerOptions));

                if (File.Exists(Path)) File.Replace(temp, Path, null);
                else File.Move(temp, Path);

                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}

/// <summary>Favourite lookups over the config's flat list.</summary>
public static class FavouriteExtensions
{
    public static bool IsFavourite(this AppConfig config, BluetoothAddress address)
        => config.Find(address) is not null;

    public static FavouriteEntry? Find(this AppConfig config, BluetoothAddress address)
    {
        var key = address.ToString();
        return config.Favourites.FirstOrDefault(
            f => string.Equals(f.Address, key, StringComparison.OrdinalIgnoreCase));
    }

    public static void AddFavourite(this AppConfig config, PairedDevice device)
    {
        if (config.IsFavourite(device.Address)) return;
        config.Favourites.Add(new FavouriteEntry
        {
            Address = device.Address.ToString(),
            Name = device.Name
        });
    }

    public static void RemoveFavourite(this AppConfig config, BluetoothAddress address)
    {
        var existing = config.Find(address);
        if (existing is not null) config.Favourites.Remove(existing);
    }
}
