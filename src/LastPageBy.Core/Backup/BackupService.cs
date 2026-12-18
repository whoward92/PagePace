using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using SQLite;

namespace LastPageBy.Core.Backup;

public sealed record BackupManifest(string App, int FormatVersion, int SchemaVersion, DateTime CreatedUtc);

[JsonSerializable(typeof(BackupManifest))]
internal sealed partial class BackupJson : JsonSerializerContext;

/// <summary>
/// A backup is a plain zip: manifest.json, lastpageby.db3 and covers/*. Restoring replaces everything,
/// after checking the file and keeping a safety copy of what was there.
/// </summary>
public sealed class BackupService(LastPageByDatabase database, AppPaths paths, TimeProvider clock)
{
    private const string AppName = "LastPageBy";
    private const int FormatVersion = 1;
    private const string ManifestEntry = "manifest.json";
    private const string DatabaseEntry = "lastpageby.db3";

    // The app was called PagePace until 1.0.0. Backups made then still restore.
    private const string FormerAppName = "PagePace";
    private const string FormerDatabaseEntry = "pagepace.db3";
    private const string CoversPrefix = "covers/";
    private const int SafetyCopiesKept = 3;

    /// <summary>Far above a real library, low enough that a hostile zip cannot fill the device.</summary>
    private const long MaxUnpackedBytes = 2L * 1024 * 1024 * 1024;

    private static readonly string[] RequiredTables = ["Book", "ReadThrough", "ReadingSession", "Setting"];

    public string SuggestedFileName => $"LastPageBy-{clock.GetLocalNow():yyyy-MM-dd-HHmm}.zip";

    /// <summary>Writes a backup into <paramref name="directory"/> and returns its path.</summary>
    public Task<string> CreateAsync(string directory) => CreateAsync(directory, SuggestedFileName);

    /// <summary>Replaces all books, history, settings and covers with the backup's.</summary>
    public async Task RestoreAsync(Stream backup)
    {
        var work = Path.Combine(paths.TempDirectory, $"restore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(work);
        try
        {
            var restoredDatabase = Path.Combine(work, DatabaseEntry);
            var restoredCovers = Path.Combine(work, "covers");
            Directory.CreateDirectory(restoredCovers);

            await Task.Run(() =>
            {
                Unpack(backup, restoredDatabase, restoredCovers);
                CheckAndUpgrade(restoredDatabase);
            }).ConfigureAwait(false);

            await CreateAsync(paths.SafetyDirectory, $"before-restore-{clock.GetUtcNow():yyyyMMdd-HHmmss-fff}.zip")
                .ConfigureAwait(false);
            await database.WhileClosedAsync(() => Swap(restoredDatabase, restoredCovers)).ConfigureAwait(false);
            PruneSafetyCopies();
        }
        finally
        {
            TryDelete(work);
        }
    }

    private async Task<string> CreateAsync(string directory, string fileName)
    {
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, fileName);
        var partial = target + ".partial";
        var copy = Path.Combine(paths.TempDirectory, $"backup-{Guid.NewGuid():N}.db3");

        try
        {
            // SQLite's own copy, so recent changes still in the write-ahead log are included.
            var db = await database.GetConnectionAsync().ConfigureAwait(false);
            await db.BackupAsync(copy).ConfigureAwait(false);

            await Task.Run(() =>
            {
                using var file = File.Create(partial);
                using var zip = new ZipArchive(file, ZipArchiveMode.Create);

                var manifest = new BackupManifest(AppName, FormatVersion, Migrations.LatestVersion, clock.GetUtcNow().UtcDateTime);
                using (var stream = zip.CreateEntry(ManifestEntry).Open())
                    JsonSerializer.Serialize(stream, manifest, BackupJson.Default.BackupManifest);

                zip.CreateEntryFromFile(copy, DatabaseEntry);

                // Covers are already compressed images.
                foreach (var cover in Directory.EnumerateFiles(paths.CoversDirectory))
                    zip.CreateEntryFromFile(cover, CoversPrefix + Path.GetFileName(cover), CompressionLevel.NoCompression);
            }).ConfigureAwait(false);

            File.Move(partial, target, overwrite: true);
            return target;
        }
        finally
        {
            TryDelete(partial);
            TryDelete(copy);
        }
    }

    private static void Unpack(Stream backup, string databaseFile, string coversDirectory)
    {
        try
        {
            using var zip = new ZipArchive(backup, ZipArchiveMode.Read, leaveOpen: true);
            CheckManifest(zip);

            var budget = MaxUnpackedBytes;
            var saved = zip.GetEntry(DatabaseEntry) ?? zip.GetEntry(FormerDatabaseEntry) ?? throw NotABackup();
            Extract(saved, databaseFile, ref budget);

            foreach (var entry in zip.Entries)
            {
                if (!entry.FullName.StartsWith(CoversPrefix, StringComparison.Ordinal))
                    continue;

                // Only plain file names: anything with a path could write outside the covers folder.
                var name = entry.FullName[CoversPrefix.Length..];
                if (name.Length == 0)
                    continue;
                if (name is "." or ".." || name.IndexOfAny(['/', '\\', ':']) >= 0)
                    throw NotABackup();

                Extract(entry, Path.Combine(coversDirectory, name), ref budget);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or EndOfStreamException)
        {
            throw NotABackup();
        }
    }

    private static void CheckManifest(ZipArchive zip)
    {
        var entry = zip.GetEntry(ManifestEntry) ?? throw NotABackup();
        if (entry.Length > 64 * 1024)
            throw NotABackup();

        using var stream = entry.Open();
        var manifest = JsonSerializer.Deserialize(stream, BackupJson.Default.BackupManifest);
        if (manifest?.App is not (AppName or FormerAppName))
            throw NotABackup();
        if (manifest.FormatVersion > FormatVersion || manifest.SchemaVersion > Migrations.LatestVersion)
            throw new TrackerException("This backup was made by a newer version of Last Page By. Update the app and try again.");
    }

    private static void Extract(ZipArchiveEntry entry, string target, ref long budget)
    {
        using var source = entry.Open();
        using var file = new FileStream(target, FileMode.CreateNew);
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            // Count real bytes: the sizes a zip declares cannot be trusted.
            budget -= read;
            if (budget < 0)
                throw new TrackerException("That file is too large to be a Last Page By backup.");
            file.Write(buffer, 0, read);
        }
    }

    private static void CheckAndUpgrade(string databaseFile)
    {
        SQLitePCL.Batteries_V2.Init();
        try
        {
            using var connection = new SQLiteConnection(databaseFile, SQLiteOpenFlags.ReadWrite);
            if (connection.ExecuteScalar<string>("PRAGMA integrity_check") != "ok" ||
                connection.ExecuteScalar<int>("SELECT COUNT(*) FROM pragma_foreign_key_check") > 0)
            {
                throw Damaged();
            }

            // The app creates only tables and indexes. A trigger or view would come along and change data later.
            if (connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type NOT IN ('table', 'index') OR sql LIKE 'CREATE VIRTUAL%'") > 0)
            {
                throw Damaged();
            }

            if (Migrations.GetVersion(connection) < 1)
                throw Damaged();

            foreach (var table in RequiredTables)
            {
                if (connection.ExecuteScalar<int>(
                        "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = ?", table) == 0)
                {
                    throw Damaged();
                }
            }

            Migrations.Apply(connection);

            // A timer that was running when the backup was made would claim to have run ever since.
            connection.DeleteAll<ActiveTimer>();

            // Leave one self-contained file behind, with no write-ahead log beside it.
            connection.ExecuteScalar<string>("PRAGMA journal_mode = DELETE");
        }
        catch (SQLiteException)
        {
            throw Damaged();
        }
    }

    /// <summary>Puts the restored files in place, or the old ones back if anything fails part way.</summary>
    private void Swap(string restoredDatabase, string restoredCovers)
    {
        var oldDatabase = paths.DatabasePath + ".old";
        var oldCovers = paths.CoversDirectory + ".old";
        TryDelete(oldDatabase);
        TryDelete(oldCovers);

        try
        {
            File.Move(paths.DatabasePath, oldDatabase);
            Directory.Move(paths.CoversDirectory, oldCovers);

            // Closing checkpoints these. Any left behind belong to the old database, not the new one.
            File.Delete(paths.DatabasePath + "-wal");
            File.Delete(paths.DatabasePath + "-shm");

            File.Copy(restoredDatabase, paths.DatabasePath);
            CopyFiles(restoredCovers, paths.CoversDirectory);
        }
        catch
        {
            if (File.Exists(oldDatabase))
                File.Move(oldDatabase, paths.DatabasePath, overwrite: true);
            if (Directory.Exists(oldCovers))
            {
                if (Directory.Exists(paths.CoversDirectory))
                    Directory.Delete(paths.CoversDirectory, recursive: true);
                Directory.Move(oldCovers, paths.CoversDirectory);
            }

            throw;
        }

        TryDelete(oldDatabase);
        TryDelete(oldCovers);
    }

    private static void CopyFiles(string from, string to)
    {
        // Copied, not moved: the temp folder can be on another volume.
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
    }

    private void PruneSafetyCopies()
    {
        foreach (var old in Directory.EnumerateFiles(paths.SafetyDirectory, "before-restore-*.zip")
                     .OrderDescending(StringComparer.Ordinal).Skip(SafetyCopiesKept).ToList())
        {
            TryDelete(old);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leftover temporary files are harmless.
        }
    }

    private static TrackerException NotABackup() => new("That file isn't a Last Page By backup, or it is damaged.");

    private static TrackerException Damaged() => new("The backup opened, but its contents are damaged. Nothing was changed.");
}
