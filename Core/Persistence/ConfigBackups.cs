using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StreamAssist.Core.Persistence;



// backups of the files in Config/, all kept in Config/Backups/, a folder per file named like the file without its
// extension (mirroring Config's folders): input.json's are Backups/input/<yyyy-MM-dd-HHmmss>[-<note>].json, e.g.
// Backups/input/2026-12-10-153000-opened.json, a script's Backups/Scripts/<id>/....cs. The app backs up every config file
// that changed since its newest backup when it opens and when it closes (BackUpChanged); a file it can't read is moved
// here before starting fresh; a script no binding has any more is backed up one last time, then deleted (its backups are
// how it comes back).
// A backup goes (Prune) only once all three are true: it's beyond its file's newest KeepNewest (or its file is gone),
// the app has been opened OpensToKeep times since it was made, and it's older than DaysToKeep. So restarting a lot
// while testing can't push something out within a week, and a week away can't either; past MaxPerFile they go anyway.
// Times are the ones in the names, so copying the folder around doesn't change which go. Every call takes the folder
// Config/ is (root; JsonFileStore.RootDir when left out), so the tests' temp folders never touch the real one
public static class ConfigBackups
{
    // constants



    public const int KeepNewest = 10;
    public const int OpensToKeep = 10;
    public const double DaysToKeep = 7;
    public const int MaxPerFile = 50;
    public const string FolderName = "Backups";



    // public



    public static string FolderIn(string? root = null) => Path.Combine(root ?? JsonFileStore.RootDir, FolderName);



    // public api



    // a file in Config/ (its path relative to it, e.g. "input.json" or "Scripts/Shared/Laugh.cs") moved or copied into
    // its backup folder, then that file's backups pruned. Gives the backup's path relative to Config/, null with why if it
    // couldn't be made (nothing is deleted then)
    public static string? TryBackUp(string relativePath, string note, bool move, out string? error, string? root = null)
    {
        root ??= JsonFileStore.RootDir;
        var source = Path.Combine(root, relativePath);
        var folder = FolderOf(relativePath, root);
        var extension = Path.GetExtension(relativePath);
        var name = DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + (note.Trim() == "" ? "" : "-" + note.Trim());
        var target = Path.Combine(folder, name + extension);

        try
        {
            Directory.CreateDirectory(folder);
            for (var n = 2; File.Exists(target); n++) target = Path.Combine(folder, $"{name}-{n}{extension}");
            if (move) File.Move(source, target);
            else File.Copy(source, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return null;
        }

        Prune(relativePath, root);
        error = null;
        return Path.GetRelativePath(root, target);
    }



    // backed up only if it isn't the same as its newest backup (or has none). True if it's backed up now (also when it
    // already was), false with why if it couldn't be
    public static bool TryBackUpIfChanged(string relativePath, string note, out string? error, string? root = null)
    {
        root ??= JsonFileStore.RootDir;
        error = null;
        try
        {
            if (BackupsOf(relativePath, root).FirstOrDefault() is { } newest && SameBytes(Path.Combine(root, relativePath), newest)) return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
        return TryBackUp(relativePath, note, move: false, out error, root) != null;
    }



    // every config file that changed since its newest backup backed up with that note: the .json files (not auth.json:
    // secrets stay out of backups; not window.json: only sizes, changes every time), the C# scripts and their Shared/
    // files, and data.db when withData (only while nothing has it open: at startup). Gives the files that couldn't be
    // backed up, each with why
    public static List<(string File, string Error)> BackUpChanged(string note, bool withData, string? root = null)
    {
        root ??= JsonFileStore.RootDir;
        var failed = new List<(string, string)>();
        foreach (var relativePath in Tracked(withData, root))
            if (!TryBackUpIfChanged(relativePath, note, out var error, root)) failed.Add((relativePath, error ?? ""));
        return failed;
    }



    // the app opened: remembered (the last OpensToKeep times), so a backup knows how many opens it has seen
    public static void RecordOpen(string? root = null)
    {
        var opens = Opens(root).Append(DateTime.Now).TakeLast(OpensToKeep).ToList();
        try
        {
            Directory.CreateDirectory(FolderIn(root));
            File.WriteAllText(OpensPath(root), JsonSerializer.Serialize(opens));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not counted this time: backups are only kept longer for it
        }
    }



    // a file's backups, newest first (full paths)
    public static List<string> BackupsOf(string relativePath, string? root = null)
    {
        var folder = FolderOf(relativePath, root);
        if (!Directory.Exists(folder)) return [];

        var extension = Path.GetExtension(relativePath);
        return Directory.GetFiles(folder)
            .Where(path => Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase) && IsStamp(Path.GetFileNameWithoutExtension(path)))
            .OrderByDescending(path => Path.GetFileName(path)[..StampLength], StringComparer.Ordinal)
            .ToList();
    }



    // deletes a file's backups that have expired (see the top), and its folder once it's empty. One that can't be
    // deleted right now (e.g. OneDrive has it) stays until next time
    public static void Prune(string relativePath, string? root = null)
    {
        root ??= JsonFileStore.RootDir;
        var exists = File.Exists(Path.Combine(root, relativePath));
        var opens = Opens(root);
        var tenthOpen = opens.Count >= OpensToKeep ? opens[^OpensToKeep] : (DateTime?)null; // made before this: OpensToKeep opens since
        var backups = BackupsOf(relativePath, root);

        for (var i = 0; i < backups.Count; i++)
        {
            var made = StampOf(backups[i]);
            var expired = i >= MaxPerFile
                || ((!exists || i >= KeepNewest) && tenthOpen is { } tenth && made < tenth && DateTime.Now - made > TimeSpan.FromDays(DaysToKeep));
            if (!expired) continue;

            try { File.Delete(backups[i]); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        var folder = FolderOf(relativePath, root);
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }



    // every file's backups pruned (at startup): also the files that are gone, e.g. a deleted script's
    public static void PruneAll(string? root = null)
    {
        root ??= JsonFileStore.RootDir;
        var backups = FolderIn(root);
        if (!Directory.Exists(backups)) return;

        foreach (var folder in Directory.GetDirectories(backups, "*", SearchOption.AllDirectories).OrderByDescending(f => f.Length))
        {
            var files = Directory.GetFiles(folder).Where(path => IsStamp(Path.GetFileNameWithoutExtension(path)));
            foreach (var extension in files.Select(Path.GetExtension).Distinct(StringComparer.OrdinalIgnoreCase))
                Prune(Path.GetRelativePath(backups, folder) + extension, root);
        }
    }



    // puts a backup (one of BackupsOf(relativePath)) back over the file, the current one backed up first ("before-restore").
    // A config file's C# scripts (the "script" ids in it) are put back as they were then too: each one's newest backup
    // from that time or before (a script that's gone and has none from then: its oldest one after); Shared/ files
    // aren't, they belong to every file. False with why if it couldn't (the file is only replaced once the backup has
    // been read and the current one backed up). The caller restarts the app, so nothing in memory saves over it
    public static bool TryRestore(string relativePath, string backupPath, out string error, string? root = null)
    {
        root ??= JsonFileStore.RootDir;
        var file = Path.Combine(root, relativePath);
        if (!BackupsOf(relativePath, root).Any(path => Path.GetFullPath(path) == Path.GetFullPath(backupPath)))
        {
            error = "not one of its backups";
            return false;
        }

        string text;
        try
        {
            text = File.ReadAllText(backupPath);
            if (Path.GetExtension(relativePath) == ".json") JsonDocument.Parse(text).Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            error = $"the backup can't be read ({ex.Message})";
            return false;
        }

        if (File.Exists(file) && TryBackUp(relativePath, "before-restore", move: false, out var backUpError, root) == null)
        {
            error = $"the current file couldn't be backed up first ({backUpError})";
            return false;
        }

        try
        {
            File.Copy(backupPath, file, overwrite: true);
            RestoreScripts(text, Path.GetFileName(backupPath)[..StampLength], root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }

        error = "";
        return true;
    }



    // the folder a file's backups go in
    public static string FolderOf(string relativePath, string? root = null) =>
        Path.Combine(FolderIn(root), Path.GetDirectoryName(relativePath) ?? "", Path.GetFileNameWithoutExtension(relativePath));



    // helpers



    private const int StampLength = 17; // yyyy-MM-dd-HHmmss



    // the config files BackUpChanged looks at, relative to Config/
    private static List<string> Tracked(bool withData, string root)
    {
        IEnumerable<string> In(string folder, string pattern) =>
            Directory.Exists(Path.Combine(root, folder))
                ? Directory.GetFiles(Path.Combine(root, folder), pattern).Select(path => Path.GetRelativePath(root, path))
                : [];

        var json = In("", "*.json").Where(path => !path.Equals("auth.json", StringComparison.OrdinalIgnoreCase) && !path.Equals("window.json", StringComparison.OrdinalIgnoreCase));
        var scripts = In("Scripts", "*.cs").Concat(In(Path.Combine("Scripts", "Shared"), "*.cs"));
        var data = withData && File.Exists(Path.Combine(root, "data.db")) ? ["data.db"] : Array.Empty<string>();
        return json.Concat(scripts).Concat(data).ToList();
    }



    // each script a restored config file uses, as it was at stamp (see TryRestore)
    private static void RestoreScripts(string configText, string stamp, string root)
    {
        var ids = System.Text.RegularExpressions.Regex.Matches(configText, @"""script""\s*:\s*""([a-z0-9]{12})""").Select(m => m.Groups[1].Value).Distinct();
        foreach (var id in ids)
        {
            var relativePath = Path.Combine("Scripts", id + ".cs");
            var current = Path.Combine(root, relativePath);
            var backups = BackupsOf(relativePath, root);
            var then = backups.FirstOrDefault(path => string.CompareOrdinal(Path.GetFileName(path)[..StampLength], stamp) <= 0)
                ?? (File.Exists(current) ? null : backups.LastOrDefault());
            if (then == null || (File.Exists(current) && SameBytes(current, then))) continue;

            if (File.Exists(current)) TryBackUp(relativePath, "before-restore", move: false, out _, root);
            File.Copy(then, current, overwrite: true);
        }
    }



    // the last OpensToKeep times the app opened, oldest first
    private static List<DateTime> Opens(string? root)
    {
        try
        {
            return File.Exists(OpensPath(root)) ? JsonSerializer.Deserialize<List<DateTime>>(File.ReadAllText(OpensPath(root))) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return []; // unknown: nothing counts as opened enough, so nothing expires early
        }
    }



    private static string OpensPath(string? root) => Path.Combine(FolderIn(root), "opens.json");



    private static DateTime StampOf(string path) =>
        DateTime.ParseExact(Path.GetFileName(path)[..StampLength], "yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);



    private static bool SameBytes(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }



    // whether a backup's name (without its extension) starts with its time (so other files in the folder are left alone)
    private static bool IsStamp(string name) =>
        name.Length >= StampLength && DateTime.TryParseExact(name[..StampLength], "yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)
        && (name.Length == StampLength || name[StampLength] == '-');
}
