using LastPageBy.Core;
using LastPageBy.Core.Books;

namespace LastPageBy.App.Services;

/// <summary>Fetches covers from the online catalogue. A missing cover is never worth an error message.</summary>
public sealed class CoverDownloader(OpenLibraryClient catalogue, CoverStore covers)
{
    public async Task<ImageSource?> ThumbnailAsync(int coverId, CancellationToken cancel) =>
        await TryGetAsync(coverId, large: false, cancel) is { } data
            ? ImageSource.FromStream(() => new MemoryStream(data))
            : null;

    /// <summary>Saves the full cover with the others and returns its file name, or null if there isn't one.</summary>
    public async Task<string?> SaveAsync(int coverId, CancellationToken cancel) =>
        await TryGetAsync(coverId, large: true, cancel) is { } data
            ? await covers.SaveAsync(data, OpenLibraryClient.ImageExtension(data)!)
            : null;

    private async Task<byte[]?> TryGetAsync(int coverId, bool large, CancellationToken cancel)
    {
        try
        {
            return await catalogue.GetCoverAsync(coverId, large, cancel);
        }
        catch (Exception ex) when (ex is TrackerException or OperationCanceledException)
        {
            return null;
        }
    }
}
