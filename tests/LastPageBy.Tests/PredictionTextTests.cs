using LastPageBy.Core.Predictions;

namespace LastPageBy.Tests;

public class PredictionTextTests
{
    private static readonly DateOnly Today = new(2026, 12, 12);

    private static Prediction Estimate(int likely, int earliest, int latest, double pace = 24, double? hours = null) =>
        new(PredictionKind.Estimate, pace, Today.AddDays(likely), Today.AddDays(earliest), Today.AddDays(latest), hours);

    [Fact]
    public void Shows_date_range_pace_and_time_left()
    {
        var prediction = Estimate(6, 4, 9, hours: 5.5);

        Assert.Equal("Finish around 18 Dec", PredictionText.Headline(prediction, Today));
        Assert.Equal("16 Dec to 21 Dec · 24 pages a day · about 5 h 30 min left", PredictionText.Detail(prediction, Today));
    }

    [Fact]
    public void Near_dates_are_words_and_next_year_is_spelled_out()
    {
        Assert.Equal("Finish around tomorrow", PredictionText.Headline(Estimate(1, 0, 30), Today));
        Assert.Equal("Today to 11 Jan 2027 · 24 pages a day", PredictionText.Detail(Estimate(1, 0, 30), Today));
    }

    [Fact]
    public void Distant_dates_are_not_given_false_precision()
    {
        var prediction = Estimate(900, 700, 3000, pace: 0.4);

        Assert.Equal("More than a year to go at this pace", PredictionText.Headline(prediction, Today));
        Assert.Equal("under 1 page a day", PredictionText.Detail(prediction, Today));
    }

    [Theory]
    [InlineData(0.001, "1 min")]
    [InlineData(0.75, "45 min")]
    [InlineData(2, "2 h")]
    [InlineData(2.25, "2 h 15 min")]
    [InlineData(14.6, "15 h")]
    public void Durations_read_naturally(double hours, string expected) =>
        Assert.Equal(expected, PredictionText.Duration(hours));
}
