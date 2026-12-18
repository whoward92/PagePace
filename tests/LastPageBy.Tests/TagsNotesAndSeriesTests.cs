using LastPageBy.Core;
using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using LastPageBy.Core.Tracking;
using SQLite;

namespace LastPageBy.Tests;

public class TagsNotesAndSeriesTests
{
    private static Task<int> AddAsync(TestApp app, string title, string tags = "", string? series = null, double? number = null) =>
        app.Tracker.AddBookAsync(
            new Book { Title = title, TotalPages = 200, SeriesName = series, SeriesNumber = number },
            new NewReadThrough(ReadingStatus.WantToRead, TrackingMode.Page),
            TrackerService.ParseTags(tags));

    [Fact]
    public void Typed_tags_are_split_trimmed_and_not_repeated() =>
        Assert.Equal(["fantasy", "Book club"], TrackerService.ParseTags(" fantasy, Book club,, Fantasy ,"));

    [Fact]
    public async Task Tags_are_shared_between_books_whatever_their_capitals()
    {
        await using var app = new TestApp();
        var first = await AddAsync(app, "A", "Fantasy, Été");
        var second = await AddAsync(app, "B", "fantasy, été");

        Assert.Equal(["Fantasy", "Été"], (await app.BookAsync(second)).Tags.Order(StringComparer.Ordinal));
        Assert.Equal(2, (await app.Tracker.GetLibraryAsync()).Tags.Count);
        Assert.Equal((await app.BookAsync(first)).Tags, (await app.BookAsync(second)).Tags);
    }

    [Fact]
    public async Task Tags_no_book_uses_disappear()
    {
        await using var app = new TestApp();
        var first = await AddAsync(app, "A", "one, two");
        var second = await AddAsync(app, "B", "two, three");

        await app.Tracker.UpdateBookAsync((await app.BookAsync(first)).Book, TrackingMode.Page, ["two"]);
        Assert.Equal(["three", "two"], (await app.Tracker.GetLibraryAsync()).Tags);

        await app.Tracker.DeleteBookAsync(second);
        Assert.Equal(["two"], (await app.Tracker.GetLibraryAsync()).Tags);
    }

    [Fact]
    public async Task Saving_a_book_without_mentioning_tags_keeps_them()
    {
        await using var app = new TestApp();
        var id = await AddAsync(app, "A", "keep");

        await app.Tracker.UpdateBookAsync((await app.BookAsync(id)).Book, TrackingMode.Page);

        Assert.Equal(["keep"], (await app.BookAsync(id)).Tags);
    }

    [Fact]
    public async Task A_tag_that_is_too_long_saves_nothing()
    {
        await using var app = new TestApp();

        await Assert.ThrowsAsync<TrackerException>(() => AddAsync(app, "A", new string('x', Tag.MaxLength + 1)));

        Assert.Empty((await app.Tracker.GetLibraryAsync()).Books);
    }

    [Fact]
    public async Task Notes_come_in_the_order_they_fall_in_the_book()
    {
        await using var app = new TestApp();
        var id = await AddAsync(app, "A");
        await app.Tracker.SaveNoteAsync(new Note { BookId = id, Text = "no place" });
        await app.Tracker.SaveNoteAsync(new Note { BookId = id, Text = "late", Position = 150 });

        // Half way through 200 pages is before page 150.
        await app.Tracker.SaveNoteAsync(new Note { BookId = id, Text = "half", Position = 50, PositionUnit = TrackingMode.Percent });
        await app.Tracker.SaveNoteAsync(new Note { BookId = id, Text = "  early  ", Position = 3, Kind = NoteKind.Quote });

        var notes = (await app.BookAsync(id)).Notes;
        Assert.Equal(["early", "half", "late", "no place"], notes.Select(n => n.Text));
        Assert.Equal(NoteKind.Quote, notes[0].Kind);
    }

    [Fact]
    public async Task Notes_can_be_changed_and_deleted()
    {
        await using var app = new TestApp();
        var id = await AddAsync(app, "A");
        await app.Tracker.SaveNoteAsync(new Note { BookId = id, Text = "first" });
        var note = (await app.BookAsync(id)).Notes[0];
        var written = note.CreatedUtc;
        app.AdvanceDays(1);

        await app.Tracker.SaveNoteAsync(new Note { Id = note.Id, BookId = id, Text = "better", Position = 10 });
        var changed = Assert.Single((await app.BookAsync(id)).Notes);
        Assert.Equal(("better", 10, written), (changed.Text, changed.Position, changed.CreatedUtc));

        await app.Tracker.DeleteNoteAsync(note.Id);
        Assert.Empty((await app.BookAsync(id)).Notes);
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.SaveNoteAsync(changed));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("   ", 5.0)]
    [InlineData("text", 201.0)]
    [InlineData("text", -1.0)]
    public async Task Notes_that_make_no_sense_are_refused(string text, double? position)
    {
        await using var app = new TestApp();
        var id = await AddAsync(app, "A");

        await Assert.ThrowsAsync<TrackerException>(() =>
            app.Tracker.SaveNoteAsync(new Note { BookId = id, Text = text, Position = position }));
    }

    [Fact]
    public async Task Deleting_a_book_deletes_its_notes()
    {
        await using var app = new TestApp();
        var id = await AddAsync(app, "A", "tag");
        await app.Tracker.SaveNoteAsync(new Note { BookId = id, Text = "gone" });

        await app.Tracker.DeleteBookAsync(id);

        var data = await app.Database.LoadAsync();
        Assert.Empty(data.Notes);
        Assert.Empty(data.BookTags);
        Assert.Empty(data.Tags);
    }

    [Fact]
    public async Task Series_run_in_order_with_unnumbered_books_last()
    {
        await using var app = new TestApp();
        await AddAsync(app, "Second", series: "Dune", number: 2);
        await AddAsync(app, "Companion", series: "dune ");
        await AddAsync(app, "Between", series: "Dune", number: 1.5);
        await AddAsync(app, "First", series: "Dune", number: 1);
        await AddAsync(app, "Other");

        var library = await app.Tracker.GetLibraryAsync();

        Assert.Equal(["First", "Between", "Second", "Companion"], library.Series("DUNE").Select(b => b.Book.Title));
        Assert.Empty(library.Series(null));
        Assert.Single(library.SeriesNames);
    }

    [Fact]
    public async Task A_series_number_needs_a_series()
    {
        await using var app = new TestApp();
        await Assert.ThrowsAsync<TrackerException>(() => AddAsync(app, "A", series: " ", number: 2));
    }

    [Fact]
    public async Task Tags_notes_and_series_survive_a_backup()
    {
        await using var app = new TestApp();
        var id = await AddAsync(app, "A", "one, two", "Saga", 2.5);
        await app.Tracker.SaveNoteAsync(new Note { BookId = id, Text = "quoted", Kind = NoteKind.Quote, Position = 7 });
        await app.Database.SaveSettingsAsync(new AppSettings { ReminderAt = new TimeOnly(20, 30) });
        var zip = await app.Backup.CreateAsync(app.Root);

        await using var other = new TestApp();
        await using (var stream = File.OpenRead(zip))
            await other.Backup.RestoreAsync(stream);

        var library = await other.Tracker.GetLibraryAsync();
        var book = Assert.Single(library.Books);
        Assert.Equal(["one", "two"], book.Tags);
        Assert.Equal(("Saga", 2.5), (book.Book.SeriesName, book.Book.SeriesNumber));
        Assert.Equal(("quoted", NoteKind.Quote, 7), (book.Notes[0].Text, book.Notes[0].Kind, book.Notes[0].Position));
        Assert.Equal(new TimeOnly(20, 30), library.Settings.ReminderAt);
    }

    [Fact]
    public async Task Books_from_version_3_are_kept_and_can_be_tagged()
    {
        SQLitePCL.Batteries_V2.Init();
        await using var app = new TestApp();
        var day = new DateTime(2026, 6, 1).Ticks;
        using (var old = new SQLiteConnection(app.Paths.DatabasePath))
        {
            Migrations.Apply(old, 3);
            old.Execute("INSERT INTO Book (Title, Authors, TotalPages, IsPageCountEstimated, CreatedUtc) VALUES ('Old', '', 100, 0, ?)", day);
            old.Execute("INSERT INTO ReadThrough (BookId, Status, TrackingMode, StartPosition, TrackedFromLocal, QueueOrder, FinishBy, CreatedUtc) VALUES (1, 1, 0, 10, ?, 4, ?, ?)", day, day, day);
        }

        var view = await app.BookAsync(1);
        Assert.Equal((4, false), (view.Current.ReadThrough.QueueOrder, view.Current.ReadThrough.IsImported));
        Assert.Null(view.Book.SeriesName);

        await app.Tracker.UpdateBookAsync(view.Book, TrackingMode.Page, ["new"]);
        Assert.Equal(["new"], (await app.BookAsync(1)).Tags);
    }
}
