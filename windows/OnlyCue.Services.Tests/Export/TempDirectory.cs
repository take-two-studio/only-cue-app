namespace OnlyCue.Services.Tests.Export;

/// <summary>A fresh, uniquely named temp folder per test, deleted on dispose —
/// the <c>setUp</c> / <c>tearDown</c> pair the Swift writer tests share.</summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory(string prefix)
    {
        Root = Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string PathTo(params string[] parts) => Path.Combine([Root, .. parts]);

    public string MakeFile(string name, params byte[] bytes)
    {
        var path = PathTo(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort, as Swift's `try? removeItem`.
        }
    }
}
