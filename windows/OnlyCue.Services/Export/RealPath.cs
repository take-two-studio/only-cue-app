using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OnlyCue.Services.Export;

/// <summary>The one path of a file or folder that can be reached by several: through links and
/// junctions, and on Windows also through a mapped drive and its network path.</summary>
internal static class RealPath
{
    /// <summary>Also works for a file that does not exist, by its folder.</summary>
    public static string Of(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (OperatingSystem.IsWindows() && FinalPath(full) is { } final)
        {
            return Path.TrimEndingDirectorySeparator(final);
        }

        if (Path.GetDirectoryName(full) is not { } parent)
        {
            return full;
        }

        var here = Path.Combine(Of(parent), Path.GetFileName(full));
        try
        {
            FileSystemInfo item = Directory.Exists(here) ? new DirectoryInfo(here) : new FileInfo(here);
            return item.ResolveLinkTarget(returnFinalTarget: true) is { } target ? Of(target.FullName) : here;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return here;
        }
    }

    private static string? FinalPath(string path)
    {
        const uint shareAll = 7;
        const uint openExisting = 3;
        const uint backupSemantics = 0x02000000; // needed to open a folder
        using var handle = CreateFile(path, 0, shareAll, 0, openExisting, backupSemantics, 0);
        if (handle.IsInvalid)
        {
            return null;
        }

        var buffer = new char[short.MaxValue];
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        if (length == 0 || length >= buffer.Length)
        {
            return null;
        }

        var final = new string(buffer, 0, (int)length);
        return final.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + final[8..]
            : final.StartsWith(@"\\?\", StringComparison.Ordinal) ? final[4..]
            : final;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);
}
