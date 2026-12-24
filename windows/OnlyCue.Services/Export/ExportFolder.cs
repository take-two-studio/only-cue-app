namespace OnlyCue.Services.Export;

/// <summary>
/// The folder handling Swift <c>BundleExportAction</c> and
/// <c>PotPlayerExportAction</c> wrap around their writers: start from a clean
/// destination (the save dialog already confirmed the overwrite), and never
/// leave a half-written folder behind on failure.
/// </summary>
public static class ExportFolder
{
    /// <summary>
    /// The path comparer to plan a <see cref="Core.Export.BundleLayout"/> with on
    /// this machine: case-insensitive on Windows and macOS, whose default file
    /// systems are, so one file reached by two spellings is copied once and two
    /// names differing only in case do not collide in the folder.
    /// </summary>
    public static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Deletes <paramref name="destination"/> if it exists, then runs
    /// <paramref name="write"/> with it. If the write throws, whatever it left at
    /// <paramref name="destination"/> is removed (best effort) and the exception
    /// propagates for the caller to report.
    /// </summary>
    public static void WriteFresh(string destination, Action<string> write)
    {
        if (Directory.Exists(destination))
        {
            Directory.Delete(destination, recursive: true);
        }
        else if (File.Exists(destination))
        {
            File.Delete(destination);
        }

        try
        {
            write(destination);
        }
        catch
        {
            try
            {
                if (Directory.Exists(destination))
                {
                    Directory.Delete(destination, recursive: true);
                }
            }
            catch (IOException)
            {
                // Swift: `try? removeItem` — cleanup failure must not mask the cause.
            }
            catch (UnauthorizedAccessException)
            {
            }

            throw;
        }
    }
}
