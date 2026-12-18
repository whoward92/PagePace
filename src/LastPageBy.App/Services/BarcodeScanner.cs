using LastPageBy.Core;

namespace LastPageBy.App.Services;

/// <summary>Opens the barcode scanner where there is one. The scanner library cannot use cameras on Windows.</summary>
public static class BarcodeScanner
{
#if ANDROID
    public static bool IsSupported => ZXing.Net.Maui.BarcodeScanning.IsSupported;
#else
    public static bool IsSupported => false;
#endif

    /// <summary>The scanner returns to the page that opened it, passing <see cref="Routes.Isbn"/>.</summary>
    public static async Task OpenAsync()
    {
        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
        {
            throw new TrackerException(
                "Last Page By needs the camera to scan. Allow it in your phone's settings, or type the ISBN instead.");
        }

        await Routes.ToScanAsync();
    }
}
