using LastPageBy.Core.Models;
using SQLite;

namespace LastPageBy.Core.Tracking;

// What the reader plans: the order of books to come, and dates to finish by.
public sealed partial class TrackerService
{
    /// <summary>Puts the books waiting to be read in this order. Any left out keep their order, after these.</summary>
    public Task SetQueueOrderAsync(IReadOnlyList<int> readThroughIds) => WriteAsync(c =>
    {
        var place = readThroughIds.Distinct().Select((id, index) => (id, index)).ToDictionary(p => p.id, p => p.index);
        var waiting = c.Table<ReadThrough>().Where(r => r.Status == ReadingStatus.WantToRead).ToList()
            .OrderBy(r => place.GetValueOrDefault(r.Id, int.MaxValue))
            .ThenBy(r => r.QueueOrder)
            .ThenBy(r => r.Id);

        var order = 1;
        foreach (var readThrough in waiting)
        {
            readThrough.QueueOrder = order++;
            c.Update(readThrough);
        }
    });

    /// <summary>Sets the day the reader wants to finish by, or clears it with null.</summary>
    public async Task SetFinishByAsync(int readThroughId, DateOnly? finishBy)
    {
        var today = await TodayAsync().ConfigureAwait(false);
        Require(finishBy is null || finishBy >= today, "Pick today or a later day.");
        await ChangeAsync(readThroughId, (_, r) =>
        {
            Require(finishBy is null || r.Status == ReadingStatus.Reading, "Only a book you're reading can have a finish-by date.");
            r.FinishBy = finishBy is { } day ? ToDateTime(day) : null;
        }).ConfigureAwait(false);
    }

    private static int NextQueueOrder(SQLiteConnection c) =>
        c.ExecuteScalar<int>("SELECT COALESCE(MAX(QueueOrder), 0) + 1 FROM ReadThrough");
}
