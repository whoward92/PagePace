using Android.App;
using Android.Content;
using Android.Provider;
using AndroidUri = Android.Net.Uri;

namespace LastPageBy.App;

/// <summary>
/// Android's own "save a file" screen. It offers the phone's storage as well as cloud drives, which a share
/// sheet does not, and needs no storage permission.
/// </summary>
internal static class SaveAs
{
    private const int RequestCode = 7301;

    private static TaskCompletionSource<AndroidUri?>? _pending;

    /// <summary>Copies a file to a place the reader picks. Returns false if they backed out.</summary>
    public static async Task<bool> SaveCopyAsync(string path, string mimeType)
    {
        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException("No screen is open to save from.");

        var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType(mimeType);
        intent.PutExtra(Intent.ExtraTitle, Path.GetFileName(path));

        _pending?.TrySetResult(null);
        var pending = _pending = new TaskCompletionSource<AndroidUri?>();
        activity.StartActivityForResult(intent, RequestCode);

        if (await pending.Task is not { } uri)
            return false;

        var resolver = activity.ContentResolver!;
        try
        {
            await using var source = File.OpenRead(path);
            await using var target = resolver.OpenOutputStream(uri, "wt")
                ?? throw new IOException("That place can't be written to.");
            await source.CopyToAsync(target);
            await target.FlushAsync();
        }
        catch
        {
            // Android has already created the file. Half a backup is worse than none.
            try { DocumentsContract.DeleteDocument(resolver, uri); }
            catch (Exception) { /* The original failure is the one worth reporting. */ }
            throw;
        }

        return true;
    }

    public static void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode == RequestCode)
            _pending?.TrySetResult(resultCode == Result.Ok ? data?.Data : null);
    }
}
