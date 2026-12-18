using Microsoft.Maui.Controls.Shapes;
using LastPageBy.App.Services;
using LastPageBy.Core.Books;
using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;

namespace LastPageBy.App;

/// <summary>Camera view that waits for a book's barcode, then goes back with its ISBN.</summary>
public sealed class ScanPage : ContentPage
{
    private readonly CameraBarcodeReaderView _camera = new()
    {
        Options = new BarcodeReaderOptions { Formats = BarcodeFormat.Ean13, AutoRotate = true, TryHarder = true },
    };

    private readonly Label _hint = new()
    {
        AutomationId = "ScanHint",
        Text = "Point at the barcode on the back cover",
        TextColor = Colors.White,
        FontFamily = "OpenSansSemibold",
        HorizontalTextAlignment = TextAlignment.Center,
    };

    private bool _isDone;

    public ScanPage()
    {
        Title = "Scan barcode";
        BackgroundColor = Colors.Black;
        SafeAreaEdges = SafeAreaEdges.All;

        var light = new Button { Text = "Light", HorizontalOptions = LayoutOptions.Center };
        light.Clicked += (_, _) => _camera.IsTorchOn = !_camera.IsTorchOn;
        _camera.BarcodesDetected += OnBarcodesDetected;

        Content = new Grid
        {
            Children =
            {
                _camera,
                new Border
                {
                    BackgroundColor = Color.FromArgb("#B0000000"),
                    StrokeThickness = 0,
                    StrokeShape = new RoundRectangle { CornerRadius = 14 },
                    Margin = 16,
                    Padding = 16,
                    VerticalOptions = LayoutOptions.End,
                    Content = new VerticalStackLayout { Spacing = 12, Children = { _hint, light } },
                },
            },
        };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _camera.IsDetecting = !_isDone;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _camera.IsDetecting = false;
        _camera.IsTorchOn = false;
    }

    // Can arrive on the camera's thread, and again before the page has closed.
    private void OnBarcodesDetected(object? sender, BarcodeDetectionEventArgs e)
    {
        var isbn = e.Results.Select(r => Isbn.ToIsbn13(r.Value)).FirstOrDefault(i => i is not null);
        Dispatcher.Dispatch(async () =>
        {
            if (_isDone)
                return;

            if (isbn is null)
            {
                _hint.Text = "That isn't a book's barcode. Look for one starting 978 or 979.";
                return;
            }

            _isDone = true;
            _camera.IsDetecting = false;
            await Routes.BackWithIsbnAsync(isbn);
        });
    }
}
