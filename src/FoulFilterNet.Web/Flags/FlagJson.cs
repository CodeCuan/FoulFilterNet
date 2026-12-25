using System.Text.Json;
using System.Text.Json.Serialization;

namespace FoulFilterNet.Web.Flags;

/// <summary>How flags are read and written, on disk and from the network alike.</summary>
public static class FlagJson
{
    /// <summary>
    /// For the files in <c>flags/</c>. Missing and null members throw a
    /// <see cref="JsonException"/> here, at the read, so a damaged record is skipped
    /// once rather than failing somewhere later.
    /// </summary>
    public static JsonSerializerOptions Stored { get; } =
        new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            WriteIndented = true,
        };

    /// <summary>
    /// For request bodies: a member the contract does not have is refused by name
    /// rather than dropped, since dropping it would lose what the user thought was saved.
    /// </summary>
    public static JsonSerializerOptions Request { get; } =
        new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };
}

/// <summary>A stretch in seconds, written as <c>[from, to]</c>.</summary>
[JsonConverter(typeof(FlagSpanConverter))]
public readonly record struct FlagSpan(double From, double To)
{
    /// <summary>Whether the two share more than an edge.</summary>
    public bool Overlaps(double start, double end) => start < To && end > From;
}

/// <summary>Reads and writes <see cref="FlagSpan"/> as a two-number array.</summary>
public sealed class FlagSpanConverter : JsonConverter<FlagSpan>
{
    public override FlagSpan Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            if (TryNumber(ref reader, out var from) && TryNumber(ref reader, out var to))
            {
                if (reader.Read() && reader.TokenType == JsonTokenType.EndArray)
                {
                    return new FlagSpan(from, to);
                }
            }
        }

        throw new JsonException("Expected [from, to], two numbers of seconds.");
    }

    public override void Write(Utf8JsonWriter writer, FlagSpan value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartArray();
        writer.WriteNumberValue(value.From);
        writer.WriteNumberValue(value.To);
        writer.WriteEndArray();
    }

    private static bool TryNumber(ref Utf8JsonReader reader, out double number)
    {
        number = 0.0;
        return reader.Read()
            && reader.TokenType == JsonTokenType.Number
            && reader.TryGetDouble(out number);
    }
}
