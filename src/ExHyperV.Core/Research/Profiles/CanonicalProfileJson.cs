using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ExHyperV.Research;

/// <summary>
/// Deterministic UTF-8 serialiser for <see cref="JsonNode"/>: object property
/// keys sorted with <see cref="StringComparer.Ordinal"/>, no indentation,
/// no byte-order mark, array order preserved.
/// </summary>
/// <remarks>
/// Same input tree → same output bytes → same SHA-256. This is the contract
/// the resolver's <c>resolvedProfileSha256</c> depends on.
/// </remarks>
public static class CanonicalProfileJson
{
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Serialise <paramref name="node"/> to canonical UTF-8 bytes.</summary>
    public static byte[] Serialize(JsonNode? node)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, WriterOptions))
        {
            WriteCanonical(writer, node);
        }
        return stream.ToArray();
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case null:
                writer.WriteNullValue();
                return;
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (KeyValuePair<string, JsonNode?> kv in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(kv.Key);
                    WriteCanonical(writer, kv.Value);
                }
                writer.WriteEndObject();
                return;
            case JsonArray arr:
                writer.WriteStartArray();
                foreach (JsonNode? item in arr)
                {
                    WriteCanonical(writer, item);
                }
                writer.WriteEndArray();
                return;
            default:
                node.WriteTo(writer);
                return;
        }
    }
}
