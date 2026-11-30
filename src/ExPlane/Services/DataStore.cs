using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ExPlane.Services;

/// <summary>A data file exists but can't be read or replaced (locked, access denied). Nothing may be saved over it.</summary>
public sealed class DataUnavailableException(string path, Exception inner)
    : IOException($"{path}\n\n{inner.Message}", inner);

/// <summary>A saved copy of all data files: one per day, plus one taken before each restore.</summary>
public sealed record Backup(string Folder, DateTime Taken, bool IsBeforeRestore)
{
    public string Title => Taken.ToString(IsBeforeRestore ? "ddd d MMM yyyy, HH:mm" : "ddd d MMM yyyy", CultureInfo.CurrentCulture);

    public string Detail => IsBeforeRestore ? "Saved before a restore" : "Saved before that day's first change";
}

/// <summary>
/// All reads and writes of exPlane's data files (settings, notes, reminders). Writes replace the file in one step and
/// are preceded by a daily backup; a damaged file is set aside and replaced by its newest good backup.
/// Names are relative to <see cref="Folder"/>, e.g. "settings.json" or "notes/abc.txt". UI thread only.
/// </summary>
public static class DataStore
{
    private const int DailyBackupsKept = 7;
    private const int BeforeRestoreKept = 3;
    private const int ReadAttempts = 10;
    private const int WriteAttempts = 3;
    private const string DayFormat = "yyyy-MM-dd";
    private const string BeforeRestorePrefix = "before-restore-";
    private const string StampFormat = "yyyyMMdd-HHmmss-fff";

    private static readonly string[] FixedFiles = { "settings.json", "reminders.json", "notes.txt" };
    private static readonly Dictionary<string, Action<string>> Formats = new();

    private static string? _backedUpDay;
    private static bool _backupFailed;
    private static bool _saveFailed;
    private static bool _frozen;

    /// <summary>%APPDATA%\exPlane, or the EXPLANE_DATA environment variable (used for testing).</summary>
    public static string Folder { get; } = Environment.GetEnvironmentVariable("EXPLANE_DATA") is { Length: > 0 } custom
        ? Path.GetFullPath(custom)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "exPlane");

    private static string BackupsFolder => Path.Combine(Folder, "backups");

    /// <summary>What was recovered while loading; shown once at startup.</summary>
    public static List<string> Notices { get; } = new();

    /// <summary>Saving or backing up failed (raised once until it works again).</summary>
    public static event Action<string>? Problem;

    /// <summary>How to check a structured file before restoring it: <paramref name="check"/> throws if it's damaged.</summary>
    public static void RegisterFormat(string name, Action<string> check) => Formats[name] = check;

    // ---- Reading ----

    /// <summary>Throws <see cref="DataUnavailableException"/> if any data file can't be read, before anything is changed.</summary>
    public static void CheckReadable() => ReadAll(Folder);

    /// <summary>
    /// Reads and parses a file. Damaged: keeps a copy and falls back to the newest good backup.
    /// Null if there is no file (unless <paramref name="restoreIfMissing"/> finds a backup) or nothing usable.
    /// </summary>
    public static T? Load<T>(string name, Func<string, T> parse, bool restoreIfMissing = false) where T : class
    {
        var path = PathOf(Folder, name);
        var bytes = ReadBytes(path);
        if (bytes is null && !restoreIfMissing) return null;
        if (bytes is not null && TryParse(bytes, parse, out var value)) return value;

        try
        {
            var problem = $"{name} was missing.";
            if (bytes is not null)
            {
                var copy = KeepDamagedCopy(name, bytes);
                problem = $"{name} was damaged. A copy was kept at {copy}.";
            }

            foreach (var backup in ListBackups().Where(b => !b.IsBeforeRestore))
            {
                byte[]? saved;
                try
                {
                    saved = ReadBytes(PathOf(backup.Folder, name));
                }
                catch (DataUnavailableException)
                {
                    continue; // try an older one
                }
                if (saved is null || !TryParse(saved, parse, out value)) continue;

                Replace(path, saved);
                Notices.Add($"{problem}\nRestored from the {backup.Title} backup.");
                return value;
            }

            if (bytes is not null)
            {
                // Out of the way, so the damaged file never ends up in a backup.
                File.Delete(path);
                Notices.Add($"{problem}\nThere was no good backup, so it starts empty.");
            }
            return null;
        }
        catch (Exception ex) when (ex is not DataUnavailableException && IsFileError(ex))
        {
            throw new DataUnavailableException(path, ex);
        }
    }

    /// <summary>Plain text needs no further parsing.</summary>
    public static string? LoadText(string name, bool restoreIfMissing = false) => Load(name, text => text, restoreIfMissing);

    /// <summary>Names of the per-tab note files ("notes/abc.txt").</summary>
    public static IReadOnlyList<string> NoteFiles() => NoteFiles(Folder);

    private static List<string> NoteFiles(string root)
    {
        var folder = Path.Combine(root, "notes");
        try
        {
            return Directory.EnumerateFiles(folder, "*.txt").Select(f => "notes/" + Path.GetFileName(f)).Order().ToList();
        }
        catch (DirectoryNotFoundException)
        {
            return new List<string>();
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            throw new DataUnavailableException(folder, ex);
        }
    }

    private static Dictionary<string, byte[]> ReadAll(string root)
    {
        var files = new Dictionary<string, byte[]>();
        foreach (var name in FixedFiles.Concat(NoteFiles(root)))
        {
            if (ReadBytes(PathOf(root, name)) is { } bytes) files[name] = bytes;
        }
        return files;
    }

    /// <summary>Null if there's no such file. Retries for ~2 s, since locks (antivirus, sync tools) are usually brief.</summary>
    private static byte[]? ReadBytes(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Opening it, unlike File.Exists, tells "missing" from "not allowed to look".
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                return memory.ToArray();
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                if (attempt >= ReadAttempts) throw new DataUnavailableException(path, ex);
                Thread.Sleep(200);
            }
        }
    }

    private static bool TryParse<T>(byte[] bytes, Func<string, T> parse, out T? value) where T : class
    {
        try
        {
            value = parse(Decode(bytes));
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            value = null;
            return false;
        }
    }

    /// <summary>Strict: invalid UTF-8, or the zero bytes a crash can leave behind, count as damage.</summary>
    private static string Decode(byte[] bytes)
    {
        try
        {
            using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, throwOnInvalidBytes: true));
            var text = reader.ReadToEnd();
            return text.Contains('\0') ? throw new InvalidDataException("Contains zero bytes.") : text;
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("Not valid text.", ex);
        }
    }

    private static string KeepDamagedCopy(string name, byte[] bytes)
    {
        var folder = Path.Combine(Folder, "damaged");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, $"{DateTime.Now.ToString(StampFormat, CultureInfo.InvariantCulture)}-{name.Replace('/', '-')}");
        using var stream = new FileStream(copy, FileMode.CreateNew);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
        return copy;
    }

    // ---- Writing ----

    /// <summary>False if it couldn't be saved; the previous version is then still intact.</summary>
    public static bool Write(string name, string text) =>
        Change(name, path => Replace(path, new UTF8Encoding(false).GetBytes(text)));

    public static bool Delete(string name) => Change(name, path =>
    {
        if (File.Exists(path)) File.Delete(path);
    });

    private static bool Change(string name, Action<string> change)
    {
        if (_frozen) return true; // a restore has just replaced everything; don't put old data back
        BackUpToday();

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                change(PathOf(Folder, name));
                _saveFailed = false;
                return true;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                if (attempt < WriteAttempts)
                {
                    Thread.Sleep(50);
                    continue;
                }
                if (!_saveFailed) Problem?.Invoke($"Couldn't save {name}: {ex.Message}");
                _saveFailed = true;
                return false;
            }
        }
    }

    /// <summary>Write-then-replace, flushed to disk first, so a crash can't leave a half-written file.</summary>
    private static void Replace(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    // ---- Backups ----

    /// <summary>Newest first.</summary>
    public static IReadOnlyList<Backup> ListBackups()
    {
        try
        {
            return Directory.EnumerateDirectories(BackupsFolder)
                .Select(AsBackup).OfType<Backup>()
                .OrderByDescending(b => b.Taken)
                .ToList();
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return Array.Empty<Backup>();
        }
    }

    /// <summary>Null for anything that isn't exactly one of our folder names, so pruning can't touch other folders.</summary>
    private static Backup? AsBackup(string folder)
    {
        var name = Path.GetFileName(folder);
        var beforeRestore = name.StartsWith(BeforeRestorePrefix, StringComparison.Ordinal);
        return DateTime.TryParseExact(beforeRestore ? name[BeforeRestorePrefix.Length..] : name,
                                      beforeRestore ? StampFormat : DayFormat,
                                      CultureInfo.InvariantCulture, DateTimeStyles.None, out var taken)
            ? new Backup(folder, taken, beforeRestore)
            : null;
    }

    private static void BackUpToday()
    {
        var day = DateTime.Now.ToString(DayFormat, CultureInfo.InvariantCulture);
        if (day == _backedUpDay) return;
        try
        {
            var target = Path.Combine(BackupsFolder, day);
            if (!Directory.Exists(target))
            {
                var files = ReadAll(Folder);
                if (files.Count == 0) return; // first run: nothing to back up yet
                SaveBackup(target, files);
                Prune();
            }
            _backedUpDay = day;
            _backupFailed = false;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            // Losing the new change would be worse than missing a backup, so saving goes ahead.
            if (!_backupFailed) Problem?.Invoke($"Couldn't make today's backup: {ex.Message}");
            _backupFailed = true;
        }
    }

    /// <summary>Built under a temporary name, so a listed backup is always complete.</summary>
    private static void SaveBackup(string target, Dictionary<string, byte[]> files)
    {
        var temp = target + ".tmp";
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        Directory.CreateDirectory(temp);
        foreach (var (name, bytes) in files) Replace(PathOf(temp, name), bytes);
        Directory.Move(temp, target);
    }

    private static void Prune()
    {
        var backups = ListBackups();
        var old = backups.Where(b => !b.IsBeforeRestore).Skip(DailyBackupsKept)
            .Concat(backups.Where(b => b.IsBeforeRestore).Skip(BeforeRestoreKept));
        foreach (var backup in old)
        {
            try
            {
                Directory.Delete(backup.Folder, recursive: true);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                // Tried again after the next backup.
            }
        }
    }

    /// <summary>
    /// Replaces all data with the backup's, after checking it and saving the current data as its own backup.
    /// Nothing is saved after this succeeds, so the app must restart. Throws (with the data unchanged) if it fails.
    /// </summary>
    public static void Restore(Backup backup)
    {
        var restored = ReadAll(backup.Folder);
        if (!restored.ContainsKey("settings.json")) throw new InvalidDataException("This backup has no settings file.");
        foreach (var (name, bytes) in restored)
        {
            var check = Formats.GetValueOrDefault(name);
            if (!TryParse(bytes, text => { check?.Invoke(text); return text; }, out _))
                throw new InvalidDataException($"{name} in this backup is damaged.");
        }

        var current = ReadAll(Folder);
        var stamp = DateTime.Now.ToString(StampFormat, CultureInfo.InvariantCulture);
        var safetyCopy = Path.Combine(BackupsFolder, BeforeRestorePrefix + stamp);
        SaveBackup(safetyCopy, current);

        try
        {
            ReplaceAll(restored);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            try
            {
                ReplaceAll(current);
            }
            catch (Exception undoError) when (IsFileError(undoError))
            {
                _frozen = true; // saving now would mix old and new data
                throw new IOException($"{ex.Message}\n\nPutting your data back failed too. It's saved in {safetyCopy}. "
                                      + "Nothing more will be saved until exPlane is restarted.", ex);
            }
            throw;
        }
        _frozen = true;
        Prune();
    }

    private static void ReplaceAll(Dictionary<string, byte[]> files)
    {
        foreach (var (name, bytes) in files) Replace(PathOf(Folder, name), bytes);
        foreach (var name in FixedFiles.Concat(NoteFiles(Folder)).Where(n => !files.ContainsKey(n)))
        {
            var path = PathOf(Folder, name);
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static string PathOf(string root, string name) => Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));

    private static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException;
}
