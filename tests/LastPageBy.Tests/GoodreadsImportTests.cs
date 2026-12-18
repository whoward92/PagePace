using System.Globalization;
using System.Text;
using LastPageBy.Core;
using LastPageBy.Core.Import;
using LastPageBy.Core.Models;
using LastPageBy.Core.Statistics;
using LastPageBy.Core.Tracking;

namespace LastPageBy.Tests;

public class GoodreadsImportTests
{
    private const string Header =
        "Book Id,Title,Author,Author l-f,Additional Authors,ISBN,ISBN13,My Rating,Average Rating,Publisher,Binding," +
        "Number of Pages,Year Published,Original Publication Year,Date Read,Date Added,Bookshelves," +
        "Bookshelves with positions,Exclusive Shelf,My Review,Spoiler,Private Notes,Read Count,Owned Copies\n";

    private static string Row(
        string title, string author = "A. Writer", string isbn13 = "", string rating = "0", string pages = "200", string read = "",
        string added = "2026/01/05", string shelves = "", string positions = "", string shelf = "to-read", string review = "",
        string notes = "", string isbn10 = "") =>
        string.Join(',', new[]
        {
            "1", title, author, "", "", $"=\"{isbn10}\"", $"=\"{isbn13}\"", rating, "4.0", "", "", pages, "2000", "2000", read, added,
            shelves, positions, shelf, review, "", notes, "1", "0",
        }.Select(field => $"\"{field.Replace("\"", "\"\"")}\"")) + "\n";

    private static ImportedBook One(string row) => Assert.Single(GoodreadsExport.Parse(Header + row).Books);

    [Fact]
    public void Reads_a_finished_book_with_everything_filled_in()
    {
        var book = One(Row("The Hobbit (The Lord of the Rings, #0)", "J.R.R.  Tolkien", "9780306406157", "4", "310", "2026/03/09",
            shelves: "fantasy, book-club", shelf: "read", review: "Loved it.<br/><br/>\"Best\" &amp; <i>only</i>, truly", notes: "Lent to Sam"));

        Assert.Equal(("The Hobbit", "J.R.R. Tolkien", "9780306406157"), (book.Book.Title, book.Book.Authors, book.Book.Isbn));
        Assert.Equal(("The Lord of the Rings", 0.0), (book.Book.SeriesName, book.Book.SeriesNumber));
        Assert.Equal((310, false), (book.Book.TotalPages, book.Book.IsPageCountEstimated));
        Assert.Equal((ReadingStatus.Finished, new DateOnly(2026, 3, 9), 4), (book.Status, book.FinishedOn, book.Rating));
        Assert.Equal(["fantasy", "book-club"], book.Tags);
        Assert.Equal("Loved it.\n\n\"Best\" & only, truly", book.Review);
        Assert.Equal("Lent to Sam", book.PrivateNote);
    }

    [Theory]
    [InlineData("Dune", "Dune", null, null)]
    [InlineData("Dune (Dune, #1)", "Dune", "Dune", 1.0)]
    [InlineData("Dune (Dune #1)", "Dune", "Dune", 1.0)]
    [InlineData("Dune (Dune, # 1)", "Dune", "Dune", 1.0)]
    [InlineData("Extra (The Locked Tomb, #0.5)", "Extra", "The Locked Tomb", 0.5)]
    [InlineData("Guards! Guards! (Discworld, #8; City Watch, #1)", "Guards! Guards!", "Discworld", 8.0)]
    [InlineData("Boxed Set (Harry Potter, #1-3)", "Boxed Set", "Harry Potter", null)]
    [InlineData("Emma (Penguin Classics)", "Emma (Penguin Classics)", null, null)]
    [InlineData("Good (Very Good) Book (Small, Angry Planet, #2)", "Good (Very Good) Book", "Small, Angry Planet", 2.0)]
    public void Finds_the_series_in_the_title(string written, string title, string? series, double? number)
    {
        var book = One(Row(written)).Book;
        Assert.Equal((title, series, number), (book.Title, book.SeriesName, book.SeriesNumber));
    }

    [Theory]
    [InlineData("to-read", "", ReadingStatus.WantToRead, 0)]
    [InlineData("currently-reading", "", ReadingStatus.Reading, 0)]
    [InlineData("read", "", ReadingStatus.Finished, 0)]
    [InlineData("Did-Not-Finish", "", ReadingStatus.Abandoned, 1)]
    [InlineData("on-hold", "", ReadingStatus.Paused, 1)]
    [InlineData("reference", "", ReadingStatus.WantToRead, 1)]
    [InlineData("favourites", "2026/01/09", ReadingStatus.Finished, 1)]
    public void Shelves_become_states_and_the_readers_own_shelves_stay_as_tags(string shelf, string read, ReadingStatus status, int tags)
    {
        var book = One(Row("A", shelf: shelf, read: read));
        Assert.Equal((status, tags), (book.Status, book.Tags.Count));
    }

    [Fact]
    public void Missing_details_are_marked_rather_than_invented()
    {
        var book = One(Row("A", pages: "", shelf: "read"));

        Assert.Equal((GoodreadsExport.PlaceholderPages, true), (book.Book.TotalPages, book.Book.IsPageCountEstimated));
        Assert.Null(book.Book.Isbn);
        Assert.Null(book.FinishedOn);
        Assert.Null(book.Rating);
        Assert.Null(book.Review);
    }

    [Fact]
    public void Reads_a_file_a_spreadsheet_saved_over()
    {
        // 13 digits became 9.78031E+12, a leading zero went missing, and dates are in the local style.
        const string rows =
            "1,Spoilt,A. Writer,,,306406152,9.78031E+12,3,4,,,250,2000,2000,05/12/2021,25/11/2021,,,read,,,,1,0\r\n" +
            "2,Also,A. Writer,,,,9.99999E+99,0,4,,,,2000,2000,,02/03/2021,,,to-read,,,,0,0\r\n";

        var books = GoodreadsExport.Parse("﻿" + Header.Replace("\n", "\r\n") + rows).Books;

        Assert.Equal("9780306406157", books[0].Book.Isbn);
        Assert.Equal(new DateOnly(2021, 12, 5), books[0].FinishedOn);
        Assert.Null(books[1].Book.Isbn);
        Assert.Equal(new DateOnly(2021, 3, 2), books[1].AddedOn);
    }

    [Theory]
    [InlineData("12/25/2021", 12, 5)]
    [InlineData("25/12/2021", 5, 12)]
    public void One_clear_date_settles_the_order_for_the_whole_file(string clear, int month, int day)
    {
        var books = GoodreadsExport.Parse(
            Header + Row("A", read: "12/05/2021", added: "12/05/2021", shelf: "read") + Row("B", added: clear)).Books;

        Assert.Equal(new DateOnly(2021, month, day), books[0].FinishedOn);
    }

    [Theory]
    [InlineData("en-GB", 12, 5)]
    [InlineData("en-US", 5, 12)]
    public void Unclear_dates_follow_the_device(string culture, int month, int day)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            Assert.Equal(new DateOnly(2021, month, day), One(Row("A", read: "05/12/2021", added: "", shelf: "read")).FinishedOn);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Reads_semicolons_and_reviews_over_several_lines()
    {
        var row = Row("A; B", shelf: "read", review: "one, two\nthree").Replace("\",\"", "\";\"");

        var book = Assert.Single(GoodreadsExport.Parse(Header.Replace(',', ';') + row).Books);

        Assert.Equal(("A; B", "one, two\nthree"), (book.Book.Title, book.Review));
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("Title,Author\nA,B\n")]
    [InlineData("PK\u0003\u0004\0\0binary")]
    public void Other_files_are_refused(string text) =>
        Assert.Throws<TrackerException>(() => GoodreadsExport.Parse(text));

    [Fact]
    public void Rows_without_a_title_are_counted_and_short_rows_are_read()
    {
        var file = GoodreadsExport.Parse(Header + Row("") + "5,Short row,Someone\n" + Row("Fine"));

        Assert.Equal(1, file.Unreadable);
        Assert.Equal(["Short row", "Fine"], file.Books.Select(b => b.Book.Title));
    }

    [Theory]
    [InlineData("Sapiens: A Brief History", "Yuval Noah Harari", "Sapiens", "Yuval Noah Harari", true)]
    [InlineData("Star Wars: One", "A", "Star Wars: Two", "A", false)]
    [InlineData("Harry Potter", "J. K. Rowling, Mary GrandPré", "harry potter", "J.K. Rowling", true)]
    [InlineData("Jane Eyre", "Charlotte Brontë", "Jane Eyre", "Charlotte Bronte", true)]
    [InlineData("Dune", "Frank Herbert", "Dune", "Someone Else", false)]
    [InlineData("Dune", "Frank Herbert", "Dune Messiah", "Frank Herbert", false)]
    public void Matches_books_by_title_and_author(string ownTitle, string ownAuthors, string title, string author, bool isSame)
    {
        var matcher = new BookMatcher([new Book { Title = ownTitle, Authors = ownAuthors }]);
        Assert.Equal(isSame, matcher.Contains(new Book { Title = title, Authors = author }));
    }

    [Fact]
    public void Within_one_list_a_subtitle_means_another_book()
    {
        var matcher = new BookMatcher([new Book { Title = "Dudes", Authors = "A" }], ignoresMissingSubtitles: false);

        Assert.False(matcher.Contains(new Book { Title = "Dudes: The Tapes", Authors = "A" }));
        Assert.True(matcher.Contains(new Book { Title = "DUDES", Authors = "A" }));
    }

    [Fact]
    public void Reads_accents_however_the_file_was_saved()
    {
        var text = Header + Row("Emma", "Charlotte Brontë");

        Assert.Equal("Charlotte Brontë", GoodreadsExport.Parse(Encoding.UTF8.GetBytes(text)).Books[0].Book.Authors);
        Assert.Equal("Charlotte Brontë", GoodreadsExport.Parse(Encoding.Latin1.GetBytes(text)).Books[0].Book.Authors);
    }

    [Fact]
    public void Matches_books_by_either_form_of_isbn()
    {
        var matcher = new BookMatcher([new Book { Title = "Anything", Authors = "X", Isbn = "0306406152" }]);
        Assert.True(matcher.Contains(new Book { Title = "Translated", Authors = "Y", Isbn = "9780306406157" }));
    }

    [Fact]
    public async Task Imported_books_count_in_totals_but_not_as_reading_done_on_a_day()
    {
        await using var app = new TestApp();
        await ImportAsync(app,
            Row("Read", pages: "300", read: "2026/05/30", rating: "5", shelf: "read", shelves: "good") +
            Row("Undated", pages: "100", shelf: "read"));

        var library = await app.Tracker.GetLibraryAsync();
        var stats = new ReadingStats(library);

        Assert.Equal(400, library.AllTime().Pages);
        Assert.Empty(library.PagesByDay);
        Assert.Null(library.UsualPagesPerDay);
        Assert.Equal(0, stats.Streak().Longest);
        Assert.Equal((1, 2), (stats.BooksFinishedThisYear, stats.BooksFinished));

        var read = library.Books.Single(b => b.Book.Title == "Read");
        Assert.Equal((ReadingStatus.Finished, 5, true), (read.Status, read.Current.ReadThrough.Rating, read.Current.ReadThrough.IsImported));
        Assert.Equal(["good"], read.Tags);
        Assert.Equal(1, read.Current.Timeline.Fraction);
    }

    [Fact]
    public async Task A_book_part_way_through_starts_from_the_page_given()
    {
        await using var app = new TestApp();
        var book = One(Row("Now", shelf: "currently-reading", notes: "from the library"));
        await app.Tracker.ImportAsync([new ImportChoice(book, 120)]);

        var view = Assert.Single((await app.Tracker.GetLibraryAsync()).Books);
        Assert.Equal((ReadingStatus.Reading, 120), (view.Status, view.Current.Timeline.CurrentPosition));
        Assert.Equal("from the library", Assert.Single(view.Notes).Text);

        await app.Tracker.LogProgressAsync(view.Current.ReadThrough.Id, 150);
        Assert.Equal(30, await app.PagesOnAsync(new DateOnly(2026, 6, 1)));
    }

    [Fact]
    public async Task Finishing_a_book_whose_place_was_never_given_is_not_a_day_of_reading()
    {
        await using var app = new TestApp();
        await ImportAsync(app, Row("Now", pages: "300", shelf: "currently-reading"));
        var view = Assert.Single((await app.Tracker.GetLibraryAsync()).Books);
        Assert.True(view.Current.IsPlaceUnknown);

        await app.Tracker.FinishAsync(view.Current.ReadThrough.Id, new DateOnly(2026, 6, 1), 4, null);

        var library = await app.Tracker.GetLibraryAsync();
        Assert.Equal((300, 0), (library.AllTime().Pages, library.PagesByDay.Count));
        Assert.Equal(1, new ReadingStats(library).BooksFinishedThisYear);
        Assert.False(library.Books[0].Current.IsPlaceUnknown);
    }

    [Fact]
    public async Task Books_to_read_join_the_end_of_the_queue_in_the_goodreads_order()
    {
        await using var app = new TestApp();
        await app.Tracker.AddBookAsync(new Book { Title = "Mine", TotalPages = 10 }, new NewReadThrough(ReadingStatus.WantToRead, TrackingMode.Page));
        await ImportAsync(app,
            Row("Newest", added: "2026/05/01") +
            Row("Third", positions: "to-read (#3), sci-fi (#1)") +
            Row("Oldest", added: "2020/05/01") +
            Row("First", positions: "sci-fi (#2), to-read (#1)"));

        Assert.Equal(["Mine", "First", "Third", "Oldest", "Newest"],
            (await app.Tracker.GetLibraryAsync()).Queue().Select(q => q.View.Book.Title));
    }

    [Fact]
    public async Task One_bad_book_adds_nothing_and_is_named()
    {
        await using var app = new TestApp();
        var books = GoodreadsExport.Parse(Header + Row("Fine") + Row("Bad", shelf: "currently-reading")).Books;

        var error = await Assert.ThrowsAsync<TrackerException>(() =>
            app.Tracker.ImportAsync([new ImportChoice(books[0]), new ImportChoice(books[1], 999)]));

        Assert.StartsWith("Bad: ", error.Message);
        Assert.Empty((await app.Tracker.GetLibraryAsync()).Books);
    }

    private static Task ImportAsync(TestApp app, string rows) =>
        app.Tracker.ImportAsync(GoodreadsExport.Parse(Header + rows).Books.Select(b => new ImportChoice(b)).ToList());
}
