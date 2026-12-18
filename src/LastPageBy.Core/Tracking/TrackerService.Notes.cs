using LastPageBy.Core.Models;
using LastPageBy.Core.Progress;
using SQLite;

namespace LastPageBy.Core.Tracking;

// Tags, notes and quotes.
public sealed partial class TrackerService
{
    /// <summary>Splits "fantasy, Book club" into separate names, dropping blanks and repeats.</summary>
    public static IReadOnlyList<string> ParseTags(string? text) =>
        (text ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Adds a note, or changes the one with the same id.</summary>
    public Task SaveNoteAsync(Note note)
    {
        note.Text = (note.Text ?? string.Empty).Trim();
        Require(note.Text.Length > 0, note.Kind == NoteKind.Quote ? "Enter the quote." : "Write something first.");
        Require(note.Text.Length <= Note.MaxLength, $"That's too long. Keep it under {Note.MaxLength:N0} characters.");

        return WriteAsync(c =>
        {
            var book = c.Find<Book>(note.BookId) ?? throw new TrackerException("That book no longer exists.");
            if (note.Position is { } position)
            {
                var max = BookMath.MaxPosition(book, note.PositionUnit);
                Require(double.IsFinite(position) && position >= 0 && position <= max,
                    $"Enter a place between 0 and {Timeline.Describe(max, note.PositionUnit)}, or leave it empty.");
            }

            if (note.Id == 0)
            {
                note.CreatedUtc = UtcNow;
                c.Insert(note);
                return;
            }

            var stored = c.Find<Note>(note.Id) ?? throw new TrackerException("That note no longer exists.");
            note.CreatedUtc = stored.CreatedUtc;
            c.Update(note);
        });
    }

    public Task DeleteNoteAsync(int noteId) => WriteAsync(c => c.Delete<Note>(noteId));

    /// <summary>Gives the book exactly these tags. Tags left on no book disappear.</summary>
    private static void SetTags(SQLiteConnection c, int bookId, IReadOnlyList<string> names)
    {
        foreach (var name in names)
            Require(name.Length <= Tag.MaxLength, $"Keep each tag under {Tag.MaxLength} characters.");

        c.Execute("DELETE FROM BookTag WHERE BookId = ?", bookId);

        // Matched here rather than in SQL, which only ignores capitals in plain English letters.
        var known = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in c.Table<Tag>())
            known.TryAdd(tag.Name, tag.Id);

        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!known.TryGetValue(name, out var tagId))
            {
                var tag = new Tag { Name = name };
                c.Insert(tag);
                tagId = tag.Id;
            }

            c.Insert(new BookTag { BookId = bookId, TagId = tagId });
        }

        RemoveUnusedTags(c);
    }

    private static void RemoveUnusedTags(SQLiteConnection c) =>
        c.Execute("DELETE FROM Tag WHERE Id NOT IN (SELECT TagId FROM BookTag)");
}
