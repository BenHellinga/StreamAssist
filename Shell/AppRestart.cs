using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Core.Persistence;

namespace StreamAssist.Shell;



// putting a config file's backup back and restarting the app with it (the config bar's Load backup…): the app loads
// each file once at startup and everything holds on to what it loaded, so a restart is what makes the whole app use it.
// The new copy is started first and waits for this one to have closed (its saves and closing backups done; its raw
// input, widget server port and connections let go) before it starts up
public static class AppRestart
{
    private const string AfterArgument = "--after";



    // restores the backup (Config/<fileName>.json from one of its backups) and restarts. False if it couldn't (logged)
    public static bool TryRestoreAndRestart(string fileName, string backupPath)
    {
        if (Environment.ProcessPath is not { } exe)
        {
            AppLog.WriteError($"can't load backup of {fileName}.json, can't find the app to restart");
            return false;
        }
        if (!ConfigBackups.TryRestore($"{fileName}.json", backupPath, out var error))
        {
            AppLog.WriteError($"can't load backup of {fileName}.json, {error}");
            return false;
        }

        JsonFileStore.StopSaving(fileName); // what's in memory now mustn't be saved over it while closing
        try
        {
            Process.Start(new ProcessStartInfo(exe, $"{AfterArgument} {Environment.ProcessId}") { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory });
        }
        catch (Exception ex)
        {
            AppLog.WriteError($"can't restart, start the app again to use the backup ({ex.Message})");
            return false;
        }

        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        return true;
    }



    // at startup (Program.Main): started by a restart, waits until the old copy has closed (at most a minute)
    public static void WaitForOldCopy(string[] args)
    {
        var at = Array.IndexOf(args, AfterArgument);
        if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], out var id)) return;

        try
        {
            using var old = Process.GetProcessById(id);
            old.WaitForExit(TimeSpan.FromMinutes(1));
        }
        catch (ArgumentException)
        {
            // already gone
        }
    }
}
