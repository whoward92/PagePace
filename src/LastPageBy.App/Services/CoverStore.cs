using LastPageBy.Core.Data;

namespace LastPageBy.App.Services;

/// <summary>Saves cover photos into the app's own folder, scaled down.</summary>
public sealed class CoverStore(AppPaths paths)
{
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"];

    public static bool CanTakePhoto => MediaPicker.Default.IsCaptureSupported;

    /// <summary>Returns the saved cover's file name, or null if the reader backed out.</summary>
    public async Task<string?> PickAsync() =>
        await SaveAsync((await MediaPicker.Default.PickPhotosAsync(Options())).FirstOrDefault());

    public async Task<string?> TakeAsync() => await SaveAsync(await MediaPicker.Default.CapturePhotoAsync(Options()));

    /// <summary>Saves a picture that is already in memory.</summary>
    public async Task<string> SaveAsync(byte[] picture, string extension)
    {
        var name = $"{Guid.NewGuid():N}{extension}";
        await File.WriteAllBytesAsync(Path.Combine(paths.CoversDirectory, name), picture);
        return name;
    }

    public void Delete(string? coverFile)
    {
        if (paths.CoverPath(coverFile) is not { } path)
            return;

        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Still on screen. A stray small image is harmless.
        }
    }

    private static MediaPickerOptions Options() => new()
    {
        Title = "Choose a cover",
        SelectionLimit = 1,
        MaximumWidth = 600,
        MaximumHeight = 900,
        CompressionQuality = 85,
        RotateImage = true,
    };

    private async Task<string?> SaveAsync(FileResult? photo)
    {
        if (photo is null)
            return null;

        var extension = Path.GetExtension(photo.FileName).ToLowerInvariant();
        if (!ImageExtensions.Contains(extension))
            extension = ".jpg";

        var name = $"{Guid.NewGuid():N}{extension}";
        await using var source = await photo.OpenReadAsync();
        await using var target = File.Create(Path.Combine(paths.CoversDirectory, name));
        await source.CopyToAsync(target);
        return name;
    }
}
