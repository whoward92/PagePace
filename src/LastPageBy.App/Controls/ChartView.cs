using LiveChartsCore;
using LiveChartsCore.Drawing;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Maui;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.Painting.Effects;

namespace LastPageBy.App.Controls;

public enum ChartKind
{
    Columns,
    Line,
}

/// <param name="Label">Short text for the axis.</param>
/// <param name="Heading">What the point is, such as a date.</param>
/// <param name="Value">Null leaves a gap.</param>
/// <param name="Text">The value in words.</param>
public sealed record ChartPoint(string Label, string Heading, double? Value, string Text);

/// <param name="LabelEvery">Show every nth axis label, so they fit on a phone.</param>
/// <param name="Goal">Drawn as a dashed line across the chart.</param>
public sealed record ChartData(ChartKind Kind, IReadOnlyList<ChartPoint> Points, int LabelEvery = 1, double? Goal = null);

/// <summary>
/// One series drawn with LiveCharts, with the tapped point described underneath. Keeps the library's types
/// out of the view models.
/// </summary>
public sealed class ChartView : ContentView
{
    private const float LabelSize = 12;
    private const string Hint = "Tap the chart to see a value.";

    public static readonly BindableProperty DataProperty = BindableProperty.Create(
        nameof(Data), typeof(ChartData), typeof(ChartView), propertyChanged: (view, _, _) => ((ChartView)view).OnDataChanged());

    private readonly CartesianChart _chart = new()
    {
        HeightRequest = 190,
        TooltipPosition = TooltipPosition.Hidden,
        ZoomMode = ZoomAndPanMode.None,
        AnimationsSpeed = TimeSpan.FromMilliseconds(250),
        BackgroundColor = Colors.Transparent,
    };

    private readonly Label _selectedText = new() { Text = Hint, AutomationId = "ChartValue" };
    private int? _selected;

    public ChartView()
    {
        // On Android the chart keeps every touch to itself, so a page could not be scrolled from on top of it.
        // This clear layer takes the taps instead and leaves swipes to the page.
        var touch = new ContentView { BackgroundColor = Colors.Transparent };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, e) => Select(e.GetPosition(touch));
        touch.GestureRecognizers.Add(tap);

        _selectedText.SetDynamicResource(StyleProperty, "Muted");
        Content = new VerticalStackLayout { Spacing = 4, Children = { new Grid { Children = { _chart, touch } }, _selectedText } };

        // The colours are drawn, not bound, so a theme change needs a redraw.
        Loaded += (_, _) => Application.Current!.RequestedThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => Application.Current!.RequestedThemeChanged -= OnThemeChanged;
    }

    public ChartData? Data
    {
        get => (ChartData?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => Draw();

    private void OnDataChanged()
    {
        _selected = null;
        _selectedText.Text = Hint;
        Draw();
    }

    private void Select(Point? position)
    {
        if (position is not { } point || Data is not { Points.Count: > 0 } data)
            return;

        var x = _chart.ScalePixelsToData(new LvcPointD(point.X, point.Y)).X;
        if (!double.IsFinite(x))
            return;

        _selected = (int)Math.Clamp(Math.Round(x), 0, data.Points.Count - 1);
        var chosen = data.Points[_selected.Value];
        _selectedText.Text = $"{chosen.Heading}: {chosen.Text}";
        ShowSections(data);
    }

    private void Draw()
    {
        if (Data is not { Points.Count: > 0 } data)
            return;

        var colors = ChartColors.Current;
        var mark = ChartColors.Skia(colors.Mark);
        var text = ChartColors.Skia(colors.Text);
        var surface = ChartColors.Skia(colors.Surface);
        var values = data.Points.Select(p => p.Value).ToArray();

        _chart.Series =
        [
            data.Kind == ChartKind.Columns
                ? new ColumnSeries<double?>
                {
                    Values = values,
                    Fill = new SolidColorPaint(mark),
                    Stroke = null,
                    MaxBarWidth = 24,
                    Padding = 2,
                    Rx = 3,
                    Ry = 3,
                }
                : new LineSeries<double?>
                {
                    Values = values,
                    Fill = null,
                    Stroke = new SolidColorPaint(mark, 2),
                    GeometrySize = 9,
                    GeometryFill = new SolidColorPaint(mark),
                    GeometryStroke = new SolidColorPaint(surface, 2),
                    LineSmoothness = 0,
                },
        ];
        _chart.XAxes =
        [
            new Axis
            {
                Labeler = value => At(data, value)?.Label ?? string.Empty,
                LabelsPaint = new SolidColorPaint(text),
                TextSize = LabelSize,
                SeparatorsPaint = null,
                MinStep = data.LabelEvery,
                ForceStepToMin = true,
            },
        ];
        _chart.YAxes =
        [
            new Axis
            {
                Labeler = value => $"{value:N0}",
                LabelsPaint = new SolidColorPaint(text),
                TextSize = LabelSize,
                SeparatorsPaint = new SolidColorPaint(ChartColors.Skia(colors.Grid), 1),
                MinLimit = 0,
                MinStep = 1,

                // The goal line is not part of the series, so the axis has to be told to reach it.
                MaxLimit = data.Goal is { } target && target >= values.Max() ? target * 1.2 : null,
            },
        ];
        ShowSections(data);
    }

    /// <summary>The goal line, and a band behind the chosen point.</summary>
    private void ShowSections(ChartData data)
    {
        var colors = ChartColors.Current;
        var sections = new List<RectangularSection>();
        if (_selected is { } index)
            sections.Add(new RectangularSection { Xi = index - 0.5, Xj = index + 0.5, Fill = new SolidColorPaint(ChartColors.Skia(colors.Grid)) });

        if (data.Goal is { } goal)
        {
            sections.Add(new RectangularSection
            {
                Yi = goal,
                Yj = goal,
                Stroke = new SolidColorPaint(ChartColors.Skia(colors.Text), 1.5f) { PathEffect = new DashEffect([6, 4]) },
            });
        }

        _chart.Sections = sections;
    }

    private static ChartPoint? At(ChartData data, double index) =>
        index >= 0 && index < data.Points.Count && index == Math.Floor(index) ? data.Points[(int)index] : null;
}
