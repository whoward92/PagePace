using System.Globalization;
using LastPageBy.Core;
using LastPageBy.Core.Models;
using LastPageBy.Core.Progress;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.Services;

/// <summary>The "I'm now on page X" conversation, shared by the Home and Book screens.</summary>
public sealed class ProgressLogger(TrackerService tracker, IDialogs dialogs)
{
    /// <summary>Returns true if anything was saved.</summary>
    public async Task<bool> LogAsync(BookView book, string input)
    {
        var readThrough = book.Current.ReadThrough;
        var mode = readThrough.TrackingMode;
        var position = ParsePosition(input, mode);
        var current = book.Current.Timeline.CurrentPosition;

        // The other app did not say how far along this book was, so nobody has yet.
        if (book.Current.IsPlaceUnknown && position > 0)
        {
            const string before = "I was already there";
            const string since = "I've read that since";
            switch (await dialogs.ChooseAsync("Did you read these pages before adding the book here?", before, since))
            {
                case before:
                    await tracker.CorrectLastAsync(readThrough.Id, position);
                    break;
                case since:
                    await tracker.LogProgressAsync(readThrough.Id, position);
                    break;
                default:
                    return false;
            }
        }
        else if (position >= current)
        {
            await tracker.LogProgressAsync(readThrough.Id, position);
        }
        else
        {
            const string fix = "Fix a mistake in my last entry";
            const string wentBack = "I went back to re-read";
            var choice = await dialogs.ChooseAsync(
                $"You were at {Timeline.Describe(current, mode)}. Why {Timeline.Describe(position, mode)}?", fix, wentBack);

            switch (choice)
            {
                case fix:
                    await tracker.CorrectLastAsync(readThrough.Id, position);
                    break;
                case wentBack:
                    await tracker.MoveBackAsync(readThrough.Id, position);
                    break;
                default:
                    return false;
            }
        }

        if (await IsFinishedAsync(book, position))
            await Routes.ToFinishAsync(book.Book.Id);

        return true;
    }

    /// <summary>Starts timing. Returns false if the reader would rather say where they are first.</summary>
    public async Task<bool> StartTimerAsync(BookView book)
    {
        if (book.Current.IsPlaceUnknown && !await dialogs.ConfirmAsync(
                "Are you at the beginning?",
                $"Last Page By doesn't know how far you are in {book.Book.Title}. If you've started it, enter the page you're on first.",
                "Yes, start timing",
                "Not yet"))
        {
            return false;
        }

        await tracker.StartTimerAsync(book.Current.ReadThrough.Id);
        return true;
    }

    /// <summary>Asks a reader who reached the last page whether they are done with the book.</summary>
    public async Task<bool> IsFinishedAsync(BookView book, double position) =>
        position >= book.Current.Timeline.EndPosition &&
        await dialogs.ConfirmAsync("Finished?", $"You've reached the end of {book.Book.Title}.", "Mark as finished", "Not yet");

    public static double ParsePosition(string? input, TrackingMode mode)
    {
        var text = (input ?? string.Empty).Trim().TrimEnd('%').Trim();
        if (mode == TrackingMode.Page)
        {
            return int.TryParse(text, NumberStyles.None, CultureInfo.CurrentCulture, out var page)
                ? page
                : throw new TrackerException("Enter a page number.");
        }

        return double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var percent)
            ? percent
            : throw new TrackerException("Enter a percentage from 0 to 100.");
    }
}
