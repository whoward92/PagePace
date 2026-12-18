namespace LastPageBy.Core.Data;

public sealed class AppPaths
{
    public AppPaths(string dataDirectory, string tempDirectory)
    {
        DatabasePath = Path.Combine(dataDirectory, "lastpageby.db3");
        CoversDirectory = Path.Combine(dataDirectory, "covers");
        SafetyDirectory = Path.Combine(dataDirectory, "safety");
        TempDirectory = tempDirectory;

        Directory.CreateDirectory(dataDirectory);
        Directory.CreateDirectory(CoversDirectory);
        Directory.CreateDirectory(TempDirectory);
    }

    public string DatabasePath { get; }

    public string CoversDirectory { get; }

    /// <summary>Automatic copies taken just before a restore.</summary>
    public string SafetyDirectory { get; }

    public string TempDirectory { get; }

    public string? CoverPath(string? coverFile) =>
        string.IsNullOrEmpty(coverFile) ? null : Path.Combine(CoversDirectory, Path.GetFileName(coverFile));
}
