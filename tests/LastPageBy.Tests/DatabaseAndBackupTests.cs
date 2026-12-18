using System.IO.Compression;
using LastPageBy.Core;
using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using SQLite;

namespace LastPageBy.Tests;

public class DatabaseAndBackupTests
{
    [Fact]
    public async Task Every_older_schema_version_upgrades()
    {
        SQLitePCL.Batteries_V2.Init();
        for (var version = 0; version <= Migrations.LatestVersion; version++)
        {
            await using var app = new TestApp();
            using (var old = new SQLiteConnection(app.Paths.DatabasePath))
                Migrations.Apply(old, version);

            await app.AddReadingAsync();

            var db = await app.Database.GetConnectionAsync();
            Assert.Equal(Migrations.LatestVersion, await db.ExecuteScalarAsync<int>("PRAGMA user_version"));
        }
    }

    [Fact]
    public async Task Books_and_history_from_the_first_release_are_kept()
    {
        SQLitePCL.Batteries_V2.Init();
        await using var app = new TestApp();
        var day = new DateTime(2026, 6, 1, 19, 0, 0).Ticks;
        using (var old = new SQLiteConnection(app.Paths.DatabasePath))
        {
            Migrations.Apply(old, 1);
            old.Execute("INSERT INTO Book (Title, Authors, TotalPages, IsPageCountEstimated, CoverFile, CreatedUtc) VALUES ('Dune', 'Frank Herbert', 400, 0, 'a.jpg', ?)", day);
            old.Execute("INSERT INTO ReadThrough (BookId, Status, TrackingMode, StartPosition, TrackedFromLocal, StartedOn, CreatedUtc) VALUES (1, 1, 0, 120, ?, ?, ?)", day, day, day);
            old.Execute("INSERT INTO ReadingSession (ReadThroughId, LoggedLocal, LoggedUtc, EndPosition, Kind) VALUES (1, ?, ?, 150, 0)", day, day);
        }

        var library = await app.Tracker.GetLibraryAsync();

        var book = Assert.Single(library.Books);
        Assert.Equal(("Dune", "a.jpg", null), (book.Book.Title, book.Book.CoverFile, book.Book.OpenLibraryKey));
        Assert.Equal((150, 30), (book.Current.Timeline.CurrentPosition, book.Current.Timeline.PagesRead));
        Assert.Null(library.Timer);
    }

    [Fact]
    public async Task Database_from_a_newer_app_is_refused()
    {
        SQLitePCL.Batteries_V2.Init();
        await using var app = new TestApp();
        using (var newer = new SQLiteConnection(app.Paths.DatabasePath))
            newer.Execute($"PRAGMA user_version = {Migrations.LatestVersion + 1}");

        await Assert.ThrowsAsync<TrackerException>(() => app.Database.LoadAsync());
    }

    [Fact]
    public async Task Settings_survive_reopening()
    {
        await using var app = new TestApp();
        await app.Database.SaveSettingsAsync(new AppSettings { WordsPerPage = 310, DayEndHour = 5 });

        await using var reopened = new LastPageByDatabase(app.Paths);

        Assert.Equal(new AppSettings { WordsPerPage = 310, DayEndHour = 5 }, await reopened.GetSettingsAsync());
    }

    [Fact]
    public async Task Backup_restores_onto_another_device()
    {
        await using var phone = new TestApp();
        var book = await phone.AddReadingAsync(title: "Dune", startAt: 120);
        await phone.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 150);
        await phone.Database.SaveSettingsAsync(new AppSettings { WordsPerPage = 300 });
        File.WriteAllBytes(Path.Combine(phone.Paths.CoversDirectory, "dune.jpg"), [1, 2, 3]);
        var zip = await phone.Backup.CreateAsync(phone.Root);

        await using var other = new TestApp();
        await other.AddReadingAsync(title: "Replaced");
        File.WriteAllBytes(Path.Combine(other.Paths.CoversDirectory, "old.jpg"), [9]);
        await RestoreAsync(other, zip);

        var library = await other.Tracker.GetLibraryAsync();
        var restored = Assert.Single(library.Books);
        Assert.Equal("Dune", restored.Book.Title);
        Assert.Equal(150, restored.Current.Timeline.CurrentPosition);
        Assert.Equal(30, restored.Current.Timeline.PagesRead);
        Assert.Equal(300, library.Settings.WordsPerPage);
        Assert.Equal(["dune.jpg"], Directory.GetFiles(other.Paths.CoversDirectory).Select(Path.GetFileName));

        // And it is a working database, not just a readable one.
        await other.Tracker.LogProgressAsync(restored.Current.ReadThrough.Id, 160);
    }

    [Fact]
    public async Task Backup_made_under_the_old_app_name_still_restores()
    {
        await using var app = new TestApp();
        await app.AddReadingAsync(title: "Dune");
        var zip = await app.Backup.CreateAsync(app.Root);
        var database = Path.Combine(app.Root, "old.db3");

        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            var current = archive.GetEntry("lastpageby.db3")!;
            current.ExtractToFile(database);
            current.Delete();
            archive.CreateEntryFromFile(database, "pagepace.db3");

            archive.GetEntry("manifest.json")!.Delete();
            using var writer = new StreamWriter(archive.CreateEntry("manifest.json").Open());
            writer.Write("""{"App":"PagePace","FormatVersion":1,"SchemaVersion":1}""");
        }

        await using var other = new TestApp();
        await RestoreAsync(other, zip);

        Assert.Equal("Dune", Assert.Single((await other.Tracker.GetLibraryAsync()).Books).Book.Title);
    }

    [Fact]
    public async Task Safety_copy_taken_before_restoring_brings_the_old_data_back()
    {
        await using var app = new TestApp();
        var empty = await app.Backup.CreateAsync(app.Root);
        await app.AddReadingAsync(title: "Precious");

        await RestoreAsync(app, empty);
        Assert.Empty((await app.Tracker.GetLibraryAsync()).Books);

        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await RestoreAsync(app, Assert.Single(Directory.GetFiles(app.Paths.SafetyDirectory)));
        Assert.Equal("Precious", Assert.Single((await app.Tracker.GetLibraryAsync()).Books).Book.Title);
    }

    [Fact]
    public async Task Only_the_latest_safety_copies_are_kept()
    {
        await using var app = new TestApp();
        var zip = await app.Backup.CreateAsync(app.Root);

        for (var i = 0; i < 5; i++)
        {
            app.Clock.Advance(TimeSpan.FromMinutes(1));
            await RestoreAsync(app, zip);
        }

        Assert.Equal(3, Directory.GetFiles(app.Paths.SafetyDirectory).Length);
    }

    public static TheoryData<string> BadBackups =>
        ["not a zip", "truncated", "no manifest", "other app", "newer", "garbage database", "path escape", "trigger", "orphans"];

    [Theory]
    [MemberData(nameof(BadBackups))]
    public async Task Bad_backups_are_refused_and_nothing_is_lost(string problem)
    {
        await using var app = new TestApp();
        await app.AddReadingAsync(title: "Precious");
        var zip = await app.Backup.CreateAsync(app.Root);
        Damage(zip, problem, app.Root);

        await Assert.ThrowsAsync<TrackerException>(() => RestoreAsync(app, zip));

        Assert.Equal("Precious", Assert.Single((await app.Tracker.GetLibraryAsync()).Books).Book.Title);
        Assert.Empty(Directory.GetFileSystemEntries(app.Paths.TempDirectory));
        Assert.Empty(Directory.GetFiles(app.Root, "escaped*", SearchOption.AllDirectories));
    }

    private static async Task RestoreAsync(TestApp app, string zip)
    {
        await using var stream = File.OpenRead(zip);
        await app.Backup.RestoreAsync(stream);
    }

    private static void Damage(string zip, string problem, string root)
    {
        switch (problem)
        {
            case "not a zip":
                File.WriteAllText(zip, "hello");
                return;
            case "truncated":
                File.WriteAllBytes(zip, File.ReadAllBytes(zip)[..200]);
                return;
        }

        using var archive = ZipFile.Open(zip, ZipArchiveMode.Update);
        switch (problem)
        {
            case "no manifest":
                archive.GetEntry("manifest.json")!.Delete();
                break;
            case "other app":
                Replace("manifest.json", """{"App":"MedTracker","FormatVersion":1,"SchemaVersion":1}""");
                break;
            case "newer":
                Replace("manifest.json", """{"App":"LastPageBy","FormatVersion":1,"SchemaVersion":999}""");
                break;
            case "garbage database":
                Replace("lastpageby.db3", new string('x', 8192));
                break;
            case "path escape":
                Replace("covers/../../../escaped.txt", "x");
                break;
            case "trigger":
                EditDatabase("CREATE TRIGGER t AFTER INSERT ON Book BEGIN DELETE FROM Setting; END");
                break;
            case "orphans":
                EditDatabase("UPDATE ReadThrough SET BookId = 999");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(problem), problem, null);
        }

        void Replace(string name, string content)
        {
            archive.GetEntry(name)?.Delete();
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(content);
        }

        void EditDatabase(string sql)
        {
            var file = Path.Combine(root, "edited.db3");
            archive.GetEntry("lastpageby.db3")!.ExtractToFile(file);
            using (var connection = new SQLiteConnection(file))
            {
                connection.Execute("PRAGMA foreign_keys = OFF");
                connection.Execute(sql);
            }

            archive.GetEntry("lastpageby.db3")!.Delete();
            archive.CreateEntryFromFile(file, "lastpageby.db3");
        }
    }
}
