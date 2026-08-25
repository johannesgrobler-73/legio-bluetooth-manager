using System.Globalization;
using System.Text;
using BtFlick.Core.Model;
using BtFlick.Core.Services;

namespace BtFlick.Diagnostics;

/// <summary>One row in the standby log.</summary>
public sealed record ProbeRecord
{
    public required DateTimeOffset Timestamp { get; init; }
    public required string Event { get; init; }
    public required BluetoothAddress Address { get; init; }
    public required string Name { get; init; }
    public bool? Enumerated { get; init; }
    public bool? Connected { get; init; }
    public int? SignalStrength { get; init; }

    /// <summary>How long the device had been idle before this probe ran.</summary>
    public TimeSpan? IdleBefore { get; init; }

    public ConnectionOutcome? Outcome { get; init; }
    public TimeSpan? ProbeElapsed { get; init; }
    public uint NativeError { get; init; }
}

/// <summary>
/// Appends probe records to a CSV and flushes each row, so an overnight run
/// that ends in a crash or a reboot still leaves usable data.
/// </summary>
public sealed class ProbeLog : IDisposable
{
    private const string Header =
        "timestamp,event,address,name,enumerated,connected,signal_dbm," +
        "idle_before_s,outcome,probe_elapsed_ms,native_error";

    private readonly StreamWriter _writer;
    private readonly List<ProbeRecord> _records = [];
    private readonly object _gate = new();

    public ProbeLog(string path)
    {
        Path = path;
        var directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var isNew = !File.Exists(path) || new FileInfo(path).Length == 0;
        _writer = new StreamWriter(path, append: true, Encoding.UTF8) { AutoFlush = true };
        if (isNew) _writer.WriteLine(Header);
    }

    public string Path { get; }

    public IReadOnlyList<ProbeRecord> Records
    {
        get { lock (_gate) return _records.ToList(); }
    }

    public void Write(ProbeRecord record)
    {
        lock (_gate)
        {
            _records.Add(record);
            _writer.WriteLine(string.Join(',',
                record.Timestamp.ToString("O", CultureInfo.InvariantCulture),
                record.Event,
                record.Address.ToString(),
                Quote(record.Name),
                Flag(record.Enumerated),
                Flag(record.Connected),
                record.SignalStrength?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                record.IdleBefore is { } idle
                    ? idle.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)
                    : string.Empty,
                record.Outcome?.ToString() ?? string.Empty,
                record.ProbeElapsed is { } elapsed
                    ? elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)
                    : string.Empty,
                record.NativeError == 0 ? string.Empty : record.NativeError.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private static string Flag(bool? value) => value is null ? string.Empty : value.Value ? "1" : "0";

    private static string Quote(string value)
        => value.Contains(',') || value.Contains('"')
            ? '"' + value.Replace("\"", "\"\"") + '"'
            : value;

    public void Dispose() => _writer.Dispose();
}
