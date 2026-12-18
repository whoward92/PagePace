using System.Globalization;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Statistics;

namespace LastPageBy.App.Controls;

/// <summary>A year of reading: one square a day, one column a week. Tap a square to see its day.</summary>
public sealed class HeatmapView : ContentView
{
    private const float Cell = 15;
    private const float Step = Cell + 2;
    private const float Top = 18;
    private const float MapHeight = Top + (7 * Step);
    private const float FontSize = 11;

    /// <summary>Days must start on a Monday and have no gaps.</summary>
    public static readonly BindableProperty DaysProperty = BindableProperty.Create(
        nameof(Days),
        typeof(IReadOnlyList<HeatmapDay>),
        typeof(HeatmapView),
        propertyChanged: (view, _, _) => ((HeatmapView)view).OnDaysChanged());

    private readonly GraphicsView _grid = new() { HeightRequest = MapHeight, BackgroundColor = Colors.Transparent };
    private readonly GraphicsView _weekdays = new() { WidthRequest = 30, HeightRequest = MapHeight, BackgroundColor = Colors.Transparent };
    private readonly ScrollView _scroller;
    private readonly Label _selectedText = MutedLabel(string.Empty);
    private readonly List<BoxView> _legend = [];
    private int? _selected;

    public HeatmapView()
    {
        _grid.Drawable = new Drawing(DrawDays);
        _weekdays.Drawable = new Drawing(DrawWeekdays);
        _scroller = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = _grid,
        };

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, e) => Select(e.GetPosition(_grid));
        _grid.GestureRecognizers.Add(tap);

        // The newest days are at the right, so start there once the width is known.
        _grid.SizeChanged += (_, _) => Dispatcher.Dispatch(ScrollToToday);
        _scroller.SizeChanged += (_, _) => Dispatcher.Dispatch(ScrollToToday);

        _selectedText.AutomationId = "HeatmapDay";

        var map = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        map.Add(_weekdays, 0);
        map.Add(_scroller, 1);

        var footer = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 12 };
        footer.Add(_selectedText, 0);
        footer.Add(BuildLegend(), 1);
        Content = new VerticalStackLayout { Spacing = 8, Children = { map, footer } };

        // The colours are drawn, not bound, so a theme change needs a redraw.
        Loaded += (_, _) => Application.Current!.RequestedThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => Application.Current!.RequestedThemeChanged -= OnThemeChanged;
    }

    public IReadOnlyList<HeatmapDay>? Days
    {
        get => (IReadOnlyList<HeatmapDay>?)GetValue(DaysProperty);
        set => SetValue(DaysProperty, value);
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => Redraw();

    private void OnDaysChanged()
    {
        var days = Days ?? [];
        _selected = null;
        _selectedText.Text = "Tap a day to see its pages.";
        _grid.WidthRequest = (days.Count + 6) / 7 * Step;
        SemanticProperties.SetDescription(
            _grid, $"You read on {PredictionText.Count(days.Count(d => d.Pages > 0), "day")} in the last year");
        Redraw();
    }

    private void Redraw()
    {
        for (var level = 0; level < _legend.Count; level++)
            _legend[level].Color = ChartColors.Current.Levels[level];
        _grid.Invalidate();
        _weekdays.Invalidate();
    }

    private void ScrollToToday()
    {
        if (_scroller.Width > 0 && _grid.Width > _scroller.Width)
            _ = _scroller.ScrollToAsync(_grid.Width - _scroller.Width, 0, false);
    }

    private void Select(Point? position)
    {
        if (position is not { } point || Days is not { } days || point.X < 0 || point.Y < Top || point.Y >= MapHeight)
            return;

        var index = ((int)(point.X / Step) * 7) + (int)((point.Y - Top) / Step);
        if (index >= days.Count)
            return;

        _selected = index;
        var day = days[index];
        _selectedText.Text = $"{day.Day:ddd d MMM yyyy}: {(day.Pages > 0 ? PredictionText.Count(day.Pages, "page") : "nothing read")}";
        _grid.Invalidate();
    }

    private void DrawDays(ICanvas canvas, RectF area)
    {
        if (Days is not { } days)
            return;

        var colors = ChartColors.Current;
        canvas.FontSize = FontSize;
        canvas.FontColor = colors.Text;
        for (var i = 0; i < days.Count; i++)
        {
            var x = i / 7 * Step;
            var y = Top + (i % 7 * Step);

            // A month is named above the week its first day falls in, if its name fits.
            if (days[i].Day.Day == 1 && x + (2 * Step) <= area.Width)
                canvas.DrawString($"{days[i].Day:MMM}", x, 0, 3 * Step, Top, HorizontalAlignment.Left, VerticalAlignment.Center);

            canvas.FillColor = colors.Levels[days[i].Level];
            canvas.FillRoundedRectangle(x, y, Cell, Cell, 3);
            if (i == _selected)
            {
                canvas.StrokeColor = colors.Text;
                canvas.StrokeSize = 2;
                canvas.DrawRoundedRectangle(x + 1, y + 1, Cell - 2, Cell - 2, 3);
            }
        }
    }

    private static void DrawWeekdays(ICanvas canvas, RectF area)
    {
        canvas.FontSize = FontSize;
        canvas.FontColor = ChartColors.Current.Text;
        foreach (var row in new[] { 0, 2, 4 })
        {
            var name = CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)(row + 1));
            canvas.DrawString(name, 0, Top + (row * Step), area.Width, Cell, HorizontalAlignment.Left, VerticalAlignment.Center);
        }
    }

    private HorizontalStackLayout BuildLegend()
    {
        var legend = new HorizontalStackLayout { Spacing = 3, Children = { MutedLabel("Less") } };
        for (var level = 0; level < 5; level++)
        {
            var box = new BoxView
            {
                WidthRequest = 12,
                HeightRequest = 12,
                CornerRadius = 3,
                VerticalOptions = LayoutOptions.Center,
                BackgroundColor = Colors.Transparent, // or the app style shows behind the corners
            };
            _legend.Add(box);
            legend.Add(box);
        }

        legend.Add(MutedLabel("More"));
        return legend;
    }

    private static Label MutedLabel(string text)
    {
        var label = new Label { Text = text, VerticalOptions = LayoutOptions.Center };
        label.SetDynamicResource(StyleProperty, "Muted");
        return label;
    }

    private sealed class Drawing(Action<ICanvas, RectF> draw) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect) => draw(canvas, dirtyRect);
    }
}
