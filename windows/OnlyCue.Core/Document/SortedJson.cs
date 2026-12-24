using System.Text.Json;
using System.Text.Json.Nodes;

namespace OnlyCue.Core.Document;

/// <summary>
/// Serialises the way Swift's <c>JSONEncoder</c> does with
/// <c>[.prettyPrinted, .sortedKeys]</c>: indented, every object's keys in
/// ordinal order. Readers never depend on key order; this keeps files written
/// on either platform diffing cleanly against each other.
/// </summary>
internal static class SortedJson
{
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = true };

    public static byte[] Serialize<T>(T value, JsonSerializerOptions options)
    {
        var node = JsonSerializer.SerializeToNode(value, options);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            Write(writer, node);
        }

        return stream.ToArray();
    }

    private static void Write(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case null:
                writer.WriteNullValue();
                break;
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (var (key, child) in obj.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(key);
                    Write(writer, child);
                }

                writer.WriteEndObject();
                break;
            case JsonArray array:
                writer.WriteStartArray();
                foreach (var child in array)
                {
                    Write(writer, child);
                }

                writer.WriteEndArray();
                break;
            default:
                node.WriteTo(writer);
                break;
        }
    }
}
