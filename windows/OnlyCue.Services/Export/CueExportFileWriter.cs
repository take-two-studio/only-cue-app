namespace OnlyCue.Services.Export;

/// <summary>Writes a cue text export (CSV / TSV / grandMA CSV) to the path the
/// save dialog returned — the write at the end of Swift
/// <c>CueCSVExportAction.run</c>.</summary>
public static class CueExportFileWriter
{
    public static void Write(string path, string body) => TextFile.WriteUtf8(path, body);
}

/// <summary>Swift's <c>String.write(to:atomically: true, encoding: .utf8)</c>:
/// UTF-8 without a BOM, via a temp file moved into place so a failed write
/// never leaves a truncated file.</summary>
internal static class TextFile
{
    private static readonly System.Text.UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static void WriteUtf8(string path, string text)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, text, Utf8NoBom);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
