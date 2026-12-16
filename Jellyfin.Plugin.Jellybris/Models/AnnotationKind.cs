using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Annotation kinds supported by the Jellybris MVP.
/// </summary>
[JsonConverter(typeof(AnnotationKindJsonConverter))]
public enum AnnotationKind
{
    /// <summary>
    /// Text or region highlight.
    /// </summary>
    Highlight,

    /// <summary>
    /// Free-form note attached to a book, page, selection or region.
    /// </summary>
    Note,

    /// <summary>
    /// Position or page bookmark.
    /// </summary>
    Bookmark
}

/// <summary>
/// Serializes <see cref="AnnotationKind"/> using the lowercase contract values
/// shared with the Flutter client (<c>highlight</c>, <c>note</c>, <c>bookmark</c>).
/// </summary>
public sealed class AnnotationKindJsonConverter : JsonConverter<AnnotationKind>
{
    /// <inheritdoc />
    public override AnnotationKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Annotation kind must be a string.");
        }

        var value = reader.GetString();
        return value?.Trim().ToLowerInvariant() switch
        {
            "highlight" => AnnotationKind.Highlight,
            "note" => AnnotationKind.Note,
            "bookmark" => AnnotationKind.Bookmark,
            _ => throw new JsonException($"Unsupported annotation kind '{value}'.")
        };
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, AnnotationKind value, JsonSerializerOptions options)
    {
        var text = value switch
        {
            AnnotationKind.Highlight => "highlight",
            AnnotationKind.Note => "note",
            AnnotationKind.Bookmark => "bookmark",
            _ => throw new JsonException($"Unsupported annotation kind '{value}'.")
        };

        writer.WriteStringValue(text);
    }
}
