using LastPageBy.Core.Books;

namespace LastPageBy.App.Services;

/// <summary>Every pushed page and how to reach it, so parameter names live in one place.</summary>
public static class Routes
{
    public const string Book = "book";
    public const string EditBook = "edit-book";
    public const string Session = "session";
    public const string Finish = "finish";
    public const string Settings = "settings";
    public const string FindBook = "find-book";
    public const string Scan = "scan";
    public const string Timer = "timer";
    public const string Note = "note";
    public const string Import = "import";

    public const string BookId = "bookId";
    public const string SessionId = "sessionId";
    public const string NoteId = "noteId";
    public const string Isbn = "isbn";
    public const string Found = "found";

    public static Task ToBookAsync(int bookId) => GoAsync($"{Book}?{BookId}={bookId}");

    public static Task ToFindBookAsync() => GoAsync(FindBook);

    public static Task ToScanAsync() => GoAsync(Scan);

    // These two pass single-use values, which Shell does not hand over again when the page is next shown.

    public static Task BackWithIsbnAsync(string isbn) =>
        Shell.Current.GoToAsync("..", new ShellNavigationQueryParameters { [Isbn] = isbn });

    public static Task ToNewBookAsync(FoundBook found) =>
        Shell.Current.GoToAsync(EditBook, new ShellNavigationQueryParameters { [Found] = found });

    public static Task ToTimerAsync() => GoAsync(Timer);

    public static Task ToEditBookAsync(int bookId) => GoAsync($"{EditBook}?{BookId}={bookId}");

    public static Task ToNewSessionAsync(int bookId) => GoAsync($"{Session}?{BookId}={bookId}");

    public static Task ToEditSessionAsync(int bookId, int sessionId) =>
        GoAsync($"{Session}?{BookId}={bookId}&{SessionId}={sessionId}");

    public static Task ToNewNoteAsync(int bookId) => GoAsync($"{Note}?{BookId}={bookId}");

    public static Task ToEditNoteAsync(int bookId, int noteId) => GoAsync($"{Note}?{BookId}={bookId}&{NoteId}={noteId}");

    public static Task ToImportAsync() => GoAsync(Import);

    public static Task ToFinishAsync(int bookId) => GoAsync($"{Finish}?{BookId}={bookId}");

    /// <summary>Swaps the current page for the finish form, so going back from it skips the old one.</summary>
    public static Task ReplaceWithFinishAsync(int bookId) => GoAsync($"../{Finish}?{BookId}={bookId}");

    public static Task ToSettingsAsync() => GoAsync(Settings);

    public static Task BackAsync() => GoAsync("..");

    /// <summary>Back to the tab, however many pages deep.</summary>
    public static Task BackToTabAsync() => Shell.Current.Navigation.PopToRootAsync();

    /// <summary>Reads a whole-number parameter, or null when it was not given.</summary>
    public static int? ReadId(IDictionary<string, object> query, string name) =>
        query.TryGetValue(name, out var value) && int.TryParse(value?.ToString(), out var id) ? id : null;

    private static Task GoAsync(string route) => Shell.Current.GoToAsync(route);
}
