using Microsoft.Maui.Controls.Shapes;

namespace PagePace.App.Controls;

/// <summary>A book cover, or the title's first letter on a coloured panel when there is no picture.</summary>
public sealed class CoverView : Border
{
    public static readonly BindableProperty CoverPathProperty = BindableProperty.Create(
        nameof(CoverPath), typeof(string), typeof(CoverView), propertyChanged: OnChanged);

    public static readonly BindableProperty BookTitleProperty = BindableProperty.Create(
        nameof(BookTitle), typeof(string), typeof(CoverView), string.Empty, propertyChanged: OnChanged);

    private readonly Image _image = new() { Aspect = Aspect.AspectFill };

    private readonly Label _initial = new()
    {
        FontFamily = "OpenSansSemibold",
        FontSize = 24,
        TextColor = Colors.White,
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center,
    };

    public CoverView()
    {
        StrokeThickness = 0;
        StrokeShape = new RoundRectangle { CornerRadius = 6 };
        BackgroundColor = Color.FromArgb("#3D7068");
        Content = new Grid { Children = { _initial, _image } };
        AutomationProperties.SetIsInAccessibleTree(this, false);
    }

    public string? CoverPath
    {
        get => (string?)GetValue(CoverPathProperty);
        set => SetValue(CoverPathProperty, value);
    }

    public string BookTitle
    {
        get => (string)GetValue(BookTitleProperty);
        set => SetValue(BookTitleProperty, value);
    }

    private static void OnChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var view = (CoverView)bindable;
        var title = view.BookTitle?.Trim();
        var hasPicture = view.CoverPath is { } path && File.Exists(path);

        view._initial.Text = string.IsNullOrEmpty(title) ? "?" : title[..1].ToUpperInvariant();
        view._initial.IsVisible = !hasPicture;
        view._image.IsVisible = hasPicture;
        view._image.Source = hasPicture ? ImageSource.FromFile(view.CoverPath) : null;
    }
}
