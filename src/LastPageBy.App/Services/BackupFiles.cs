using LastPageBy.Core.Backup;

namespace LastPageBy.App.Services;

/// <summary>Gets backups out of and into the app, the way each platform expects.</summary>
public sealed class BackupFiles(BackupService backup)
{
    /// <summary>Returns where the file was saved, or null if the reader backed out.</summary>
    public async Task<string?> ExportAsync()
    {
#if ANDROID
        var folder = Path.Combine(FileSystem.CacheDirectory, "outgoing-backup");
        try
        {
            var path = await backup.CreateAsync(folder);
            return await SaveAs.SaveCopyAsync(path, "application/zip") ? Path.GetFileName(path) : null;
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
#else
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Last Page By backups");
        return await backup.CreateAsync(folder);
#endif
    }

    /// <summary>Returns the chosen file, or null if the reader backed out.</summary>
    public static Task<FileResult?> PickAsync() => FilePicker.Default.PickAsync(new PickOptions
    {
        PickerTitle = "Choose a Last Page By backup",
        FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            [DevicePlatform.Android] = ["application/zip", "application/x-zip-compressed", "application/octet-stream"],
            [DevicePlatform.WinUI] = [".zip"],
        }),
    });

    public async Task RestoreAsync(FileResult file)
    {
        // A zip is read from its end, which streams handed over by other Android apps cannot do.
        var local = Path.Combine(FileSystem.CacheDirectory, $"incoming-{Guid.NewGuid():N}.zip");
        try
        {
            await using (var source = await file.OpenReadAsync())
            await using (var target = File.Create(local))
                await source.CopyToAsync(target);

            await using var stream = File.OpenRead(local);
            await backup.RestoreAsync(stream);
        }
        finally
        {
            File.Delete(local);
        }
    }
}
