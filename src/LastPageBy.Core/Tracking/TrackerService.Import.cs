using LastPageBy.Core.Import;
using LastPageBy.Core.Models;
using LastPageBy.Core.Progress;

namespace LastPageBy.Core.Tracking;

/// <param name="CurrentPage">Where the reader is, for a book they are part way through.</param>
public sealed record ImportChoice(ImportedBook Imported, int CurrentPage = 0);

// Bringing in books from another app.
public sealed partial class TrackerService
{
    /// <summary>
    /// Adds books read elsewhere, all or none. Pages already read become the starting position, so they count in
    /// all-time totals but never as reading done on a day, which would distort pace, streaks and charts.
    /// </summary>
    public async Task ImportAsync(IReadOnlyList<ImportChoice> choices)
    {
        var today = await TodayAsync().ConfigureAwait(false);
        var now = NowLocal;

        await WriteAsync(c =>
        {
            var place = NextQueueOrder(c);

            // Books to read join the queue in the order the reader had them, or else the order they were added.
            foreach (var choice in choices
                         .OrderBy(choice => choice.Imported.QueuePosition ?? int.MaxValue)
                         .ThenBy(choice => choice.Imported.AddedOn ?? DateOnly.MaxValue))
            {
                var (book, status, tags, finishedOn, addedOn, _, rating, review, privateNote) = choice.Imported;
                try
                {
                    Clean(book);
                    var finished = finishedOn <= today ? finishedOn : null;
                    var readThrough = new ReadThrough
                    {
                        Status = status,
                        IsImported = true,
                        StartPosition = status switch
                        {
                            ReadingStatus.Finished => book.EndPage,
                            ReadingStatus.Reading or ReadingStatus.Paused => choice.CurrentPage,
                            _ => 0,
                        },
                        TrackedFromLocal = status is ReadingStatus.Reading or ReadingStatus.WantToRead ? now : Earlier(finished ?? addedOn),
                        FinishedOn = finished is { } day ? ToDateTime(day) : null,
                        Rating = status == ReadingStatus.Finished ? rating : null,
                        Review = review,
                        QueueOrder = place++,
                        CreatedUtc = UtcNow,
                    };
                    Timeline.Validate(book, readThrough, []);

                    book.CreatedUtc = UtcNow;
                    c.Insert(book);
                    readThrough.BookId = book.Id;
                    c.Insert(readThrough);
                    SetTags(c, book.Id, tags);
                    if (privateNote is not null)
                        c.Insert(new Note { BookId = book.Id, Text = privateNote, CreatedUtc = UtcNow });
                }
                catch (TrackerException ex)
                {
                    throw new TrackerException($"{book.Title}: {ex.Message} Nothing was added.");
                }
            }
        }).ConfigureAwait(false);

        DateTime Earlier(DateOnly? day) => day is { } known && known < today ? known.ToDateTime(new TimeOnly(12, 0)) : now;
    }
}
