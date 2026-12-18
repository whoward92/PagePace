using LastPageBy.Core.Predictions;

namespace LastPageBy.Tests;

public class FinishPredictorTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private static Prediction Predict(
        double remaining, double[] pagesUpToToday, int? trackedDaysAgo = null, double? usual = null, double? perHour = null)
    {
        var byDay = pagesUpToToday
            .Select((pages, i) => (Day: Today.AddDays(i - pagesUpToToday.Length + 1), pages))
            .Where(d => d.pages > 0)
            .ToDictionary(d => d.Day, d => d.pages);

        return FinishPredictor.Predict(new PredictionInput
        {
            RemainingPages = remaining,
            PagesByDay = byDay,
            TrackedFrom = Today.AddDays(-(trackedDaysAgo ?? pagesUpToToday.Length - 1)),
            Today = Today,
            UsualPagesPerDay = usual,
            PagesPerHour = perHour,
        });
    }

    [Fact]
    public void Steady_reader_who_read_today_finishes_counting_from_tomorrow()
    {
        var result = Predict(100, Enumerable.Repeat(20.0, 14).ToArray());

        Assert.Equal(PredictionKind.Estimate, result.Kind);
        Assert.Equal(20, result.PagesPerDay, 6);
        Assert.Equal(Today.AddDays(5), result.Likely);
    }

    [Fact]
    public void Unread_today_is_not_a_zero_day_and_can_still_be_read_on()
    {
        var pages = Enumerable.Repeat(20.0, 14).Append(0).ToArray();

        var result = Predict(100, pages);

        Assert.Equal(20, result.PagesPerDay, 6);
        Assert.Equal(Today.AddDays(4), result.Likely);
    }

    [Fact]
    public void Days_without_reading_slow_the_pace()
    {
        var everyDay = Predict(300, Enumerable.Repeat(30.0, 14).ToArray());
        var everyOtherDay = Predict(300, Enumerable.Range(0, 14).Select(i => i % 2 == 1 ? 30.0 : 0).ToArray());

        Assert.InRange(everyOtherDay.PagesPerDay, 14, 17);
        Assert.True(everyOtherDay.Likely > everyDay.Likely);
    }

    [Fact]
    public void Recent_days_weigh_more_than_old_ones()
    {
        double[] slowThenFast = [.. Enumerable.Repeat(10.0, 7), .. Enumerable.Repeat(30.0, 7)];

        Assert.True(Predict(300, slowThenFast).PagesPerDay > 20);
        Assert.True(Predict(300, slowThenFast.Reverse().ToArray()).PagesPerDay < 20);
    }

    [Fact]
    public void Range_surrounds_the_likely_date_and_is_wider_for_irregular_readers()
    {
        var steady = Predict(300, Enumerable.Repeat(20.0, 14).ToArray());
        var irregular = Predict(300, Enumerable.Range(0, 14).Select(i => i % 4 == 1 ? 80.0 : 0).ToArray());

        Assert.True(steady.Earliest < steady.Likely && steady.Likely < steady.Latest);
        Assert.True(Margin(irregular) > Margin(steady));

        static double Margin(Prediction p) =>
            (double)(p.Latest!.Value.DayNumber - p.Earliest!.Value.DayNumber) / (p.Likely!.Value.DayNumber - Today.DayNumber);
    }

    [Fact]
    public void First_ever_book_needs_two_days_before_predicting()
    {
        Assert.Equal(PredictionKind.NotEnoughData, Predict(300, [40]).Kind);
        Assert.Equal(PredictionKind.Estimate, Predict(300, [40, 40]).Kind);
    }

    [Fact]
    public void New_book_borrows_the_usual_pace_then_outgrows_it()
    {
        var unread = Predict(300, [0], usual: 25);
        var oneDay = Predict(300, [10], usual: 25);
        var fullWindow = Predict(300, Enumerable.Repeat(10.0, 14).ToArray(), usual: 25);

        Assert.Equal(25, unread.PagesPerDay, 6);
        Assert.InRange(oneDay.PagesPerDay, 15, 24);
        Assert.Equal(10, fullWindow.PagesPerDay, 6);
    }

    [Theory]
    [InlineData(13, PredictionKind.Estimate)]
    [InlineData(14, PredictionKind.Stalled)]
    public void Fourteen_silent_days_is_stalled(int silentDays, PredictionKind expected)
    {
        double[] pages = [50, 50, .. Enumerable.Repeat(0.0, silentDays)];

        Assert.Equal(expected, Predict(300, pages).Kind);
    }

    [Fact]
    public void Hours_left_comes_from_reading_speed()
    {
        Assert.Equal(5, Predict(200, [20, 20], perHour: 40).HoursLeft);
        Assert.Null(Predict(200, [20, 20]).HoursLeft);
    }

    [Fact]
    public void Nothing_left_is_done() => Assert.Equal(PredictionKind.Done, Predict(0, [20, 20]).Kind);

    [Fact]
    public void Tiny_pace_does_not_overflow_the_calendar()
    {
        var result = Predict(50_000, [0.01, 0.01]);

        Assert.Equal(PredictionKind.Estimate, result.Kind);
        Assert.True(result.Latest >= result.Likely);
    }
}
