using OnlyCue.Core.Ma2;

namespace OnlyCue.Services.Export;

/// <summary>
/// Writes an <see cref="Ma2PluginBundle"/>'s two files — the Lua plugin and its
/// manifest XML — into a chosen directory (#683, Approach C). Mirrors Swift
/// <c>MA2PluginWriter</c> (<c>OnlyCue/MA2/MA2PluginWriter.swift</c>). The
/// sequence and timecode XML of a push plan are not written here: the plugin
/// carries them inline, and the FTP path uploads them.
/// </summary>
public static class Ma2PluginWriter
{
    /// <summary>Writes both files (UTF-8, no BOM) and returns their paths, Lua first.</summary>
    public static IReadOnlyList<string> Write(Ma2PluginBundle bundle, string directory)
    {
        var luaPath = Path.Combine(directory, bundle.LuaFilename);
        var xmlPath = Path.Combine(directory, bundle.ManifestFilename);
        TextFile.WriteUtf8(luaPath, bundle.Lua);
        TextFile.WriteUtf8(xmlPath, bundle.ManifestXml);
        return [luaPath, xmlPath];
    }
}
