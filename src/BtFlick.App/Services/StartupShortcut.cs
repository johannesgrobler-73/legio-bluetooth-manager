using System;
using System.IO;

namespace BtFlick.App.Services;

/// <summary>
/// Manages the shortcut in the user's Startup folder. That is the deployment
/// model the brief asks for: no installer, no service, no admin rights - the
/// exe just runs at logon like any other user program.
/// </summary>
public static class StartupShortcut
{
    private const string ShortcutName = "btflick.lnk";

    public static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), ShortcutName);

    public static bool Exists => File.Exists(ShortcutPath);

    /// <summary>
    /// Creates or removes the shortcut. Returns false if the shell refused,
    /// which is reported in the tray menu rather than thrown - failing to set
    /// autostart is not a reason to take the app down.
    /// </summary>
    public static bool Set(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                if (Exists) File.Delete(ShortcutPath);
                return true;
            }

            var exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath)) return false;

            // WScript.Shell is the only way to author a .lnk without either
            // shipping a dependency or hand-writing the shell link binary format.
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return false;

            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell is null) return false;

            dynamic shortcut = shell.CreateShortcut(ShortcutPath);
            shortcut.TargetPath = exePath;
            shortcut.WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty;
            shortcut.Description = "btflick - Bluetooth quick-connect";
            shortcut.Save();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or System.Runtime.InteropServices.COMException
                                       or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return false;
        }
    }
}
