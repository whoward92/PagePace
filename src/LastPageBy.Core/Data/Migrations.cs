using SQLite;

namespace LastPageBy.Core.Data;

/// <summary>
/// Numbered schema upgrades. The database's PRAGMA user_version is the number of steps applied.
/// Only ever append: a step that has shipped must not change.
/// </summary>
public static class Migrations
{
    private static readonly string[][] Steps =
    [
        // 1: books, read-throughs, sessions, settings
        [
            """
            CREATE TABLE Book (
                Id INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                Title TEXT NOT NULL,
                Authors TEXT NOT NULL,
                Isbn TEXT NULL,
                TotalPages INTEGER NOT NULL CHECK (TotalPages > 0),
                LastReadingPage INTEGER NULL,
                IsPageCountEstimated INTEGER NOT NULL,
                WordsPerPage INTEGER NULL,
                TotalWords INTEGER NULL,
                CoverFile TEXT NULL,
                CreatedUtc INTEGER NOT NULL
            )
            """,
            """
            CREATE TABLE ReadThrough (
                Id INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                BookId INTEGER NOT NULL REFERENCES Book (Id) ON DELETE CASCADE,
                Status INTEGER NOT NULL,
                TrackingMode INTEGER NOT NULL,
                StartPosition REAL NOT NULL,
                TrackedFromLocal INTEGER NOT NULL,
                StartedOn INTEGER NULL,
                FinishedOn INTEGER NULL,
                Rating INTEGER NULL,
                Review TEXT NULL,
                CreatedUtc INTEGER NOT NULL
            )
            """,
            "CREATE INDEX IX_ReadThrough_BookId ON ReadThrough (BookId)",
            """
            CREATE TABLE ReadingSession (
                Id INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                ReadThroughId INTEGER NOT NULL REFERENCES ReadThrough (Id) ON DELETE CASCADE,
                LoggedLocal INTEGER NOT NULL,
                LoggedUtc INTEGER NOT NULL,
                EndPosition REAL NOT NULL,
                DurationSeconds INTEGER NULL,
                Kind INTEGER NOT NULL
            )
            """,
            "CREATE INDEX IX_ReadingSession_ReadThroughId ON ReadingSession (ReadThroughId)",
            "CREATE TABLE Setting (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL)",
        ],

        // 2: online catalogue key, reading timer
        [
            "ALTER TABLE Book ADD COLUMN OpenLibraryKey TEXT NULL",
            """
            CREATE TABLE ActiveTimer (
                Id INTEGER PRIMARY KEY NOT NULL CHECK (Id = 1),
                ReadThroughId INTEGER NOT NULL REFERENCES ReadThrough (Id) ON DELETE CASCADE,
                RunningSinceUtc INTEGER NULL,
                PausedUtc INTEGER NULL,
                EarlierSeconds INTEGER NOT NULL
            )
            """,
        ],

        // 3: reading queue, finish-by dates
        [
            "ALTER TABLE ReadThrough ADD COLUMN QueueOrder INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE ReadThrough ADD COLUMN FinishBy INTEGER NULL",

            // Books already waiting queue up in the order they were added.
            "UPDATE ReadThrough SET QueueOrder = Id",
        ],

        // 4: series, tags, notes, imported books
        [
            "ALTER TABLE Book ADD COLUMN SeriesName TEXT NULL",
            "ALTER TABLE Book ADD COLUMN SeriesNumber REAL NULL",
            "ALTER TABLE ReadThrough ADD COLUMN IsImported INTEGER NOT NULL DEFAULT 0",
            "CREATE TABLE Tag (Id INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, Name TEXT NOT NULL)",
            """
            CREATE TABLE BookTag (
                Id INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                BookId INTEGER NOT NULL REFERENCES Book (Id) ON DELETE CASCADE,
                TagId INTEGER NOT NULL REFERENCES Tag (Id) ON DELETE CASCADE,
                UNIQUE (BookId, TagId)
            )
            """,
            "CREATE INDEX IX_BookTag_TagId ON BookTag (TagId)",
            """
            CREATE TABLE Note (
                Id INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                BookId INTEGER NOT NULL REFERENCES Book (Id) ON DELETE CASCADE,
                Kind INTEGER NOT NULL,
                Position REAL NULL,
                PositionUnit INTEGER NOT NULL,
                Text TEXT NOT NULL,
                CreatedUtc INTEGER NOT NULL
            )
            """,
            "CREATE INDEX IX_Note_BookId ON Note (BookId)",
        ],
    ];

    public static int LatestVersion => Steps.Length;

    public static int GetVersion(SQLiteConnection connection) =>
        connection.ExecuteScalar<int>("PRAGMA user_version");

    public static void Apply(SQLiteConnection connection) => Apply(connection, LatestVersion);

    /// <summary>Upgrades to <paramref name="targetVersion"/>. Tests use this to build older databases.</summary>
    public static void Apply(SQLiteConnection connection, int targetVersion)
    {
        var version = GetVersion(connection);
        if (version > LatestVersion)
            throw new TrackerException("This data was saved by a newer version of Last Page By. Update the app to open it.");

        for (; version < targetVersion; version++)
        {
            var step = version;
            connection.RunInTransaction(() =>
            {
                foreach (var sql in Steps[step])
                    connection.Execute(sql);

                // PRAGMA takes no parameters. The value is our own loop counter.
                connection.Execute($"PRAGMA user_version = {step + 1}");
            });
        }
    }
}
