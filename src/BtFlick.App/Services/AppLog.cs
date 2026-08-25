using System;
using System.IO;

namespace BtFlick.App.Services;

/// <summary>
/// A deliberately tiny log. A tray app has nowhere to print a stack trace, so
/// without this a startup failure just looks like "the icon never appeared".
/// </summary>
public static class AppLog
{
    private static readonly object Gate = new();

    public static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "btflick", "btflick.log");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var directory = System.IO.Path.GetDirectoryName(Path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                // Keep the file from growing without bound across many logons.
                if (File.Exists(Path) && new FileInfo(Path).Length > 256 * 1024)
                    File.Delete(Path);

                File.AppendAllText(Path, $"{DateTimeOffset.Now:O}  {message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never be the thing that takes the app down.
        }
    }

    public static void Write(string context, Exception exception)
        => Write($"{context}: {exception.GetType().Name}: {exception.Message}{Environment.NewLine}{exception}");
}
