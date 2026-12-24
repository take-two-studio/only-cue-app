using OnlyCue.Core.Document;

namespace OnlyCue.Services.Documents;

/// <summary>
/// Opens and saves <c>.cuelist</c> files — the file-wrapper half of Swift
/// <c>CueListDocument</c> (<c>OnlyCue/Document/CueListDocument.swift</c>) that
/// SwiftUI's <c>FileDocument</c> provides on macOS. Encoding, encryption and
/// migration stay in <see cref="CueListDocument"/>.
/// </summary>
public sealed class DocumentFileService
{
    public const string FileExtension = ".cuelist";

    /// <summary>Reads, decrypts (or passes through a legacy plaintext file) and
    /// migrates the document at <paramref name="path"/>.</summary>
    /// <exception cref="FileNotFoundException">No file there.</exception>
    /// <exception cref="Exception">A malformed envelope, a failed decryption or
    /// a schema from a newer build, as <see cref="CueListDocument.DecodeModel"/>
    /// reports it.</exception>
    public ProjectModel Open(string path) => CueListDocument.DecodeModel(File.ReadAllBytes(path));

    public CueListDocument OpenDocument(string path) => new(Open(path));

    /// <summary>
    /// Encodes and seals <paramref name="model"/>, then replaces
    /// <paramref name="path"/> atomically: the bytes go to a temp file in the
    /// same folder, which is renamed over the target. An interrupted save leaves
    /// the previous file intact.
    /// </summary>
    public void Save(ProjectModel model, string path)
    {
        var bytes = CueListDocument.EncodeModel(model);
        var fullPath = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(fullPath)!;
        var temp = Path.Combine(folder, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, fullPath, overwrite: true);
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
