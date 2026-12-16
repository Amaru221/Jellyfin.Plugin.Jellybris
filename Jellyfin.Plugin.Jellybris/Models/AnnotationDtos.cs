using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Request payload to create, update or upsert an annotation.
/// The user identifier is never accepted from the client.
/// </summary>
public sealed record AnnotationUpsertRequest
{
    /// <summary>
    /// Gets the client-generated stable identifier (UUID).
    /// </summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    /// <summary>
    /// Gets the Jellyfin library item identifier.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the annotation kind.
    /// </summary>
    [JsonPropertyName("kind")]
    public AnnotationKind Kind { get; init; } = AnnotationKind.Highlight;

    /// <summary>
    /// Gets the book format.
    /// </summary>
    [JsonPropertyName("format")]
    public string Format { get; init; } = string.Empty;

    /// <summary>
    /// Gets the EPUB CFI start locator.
    /// </summary>
    [JsonPropertyName("cfiStart")]
    public string CfiStart { get; init; } = string.Empty;

    /// <summary>
    /// Gets the EPUB CFI end locator.
    /// </summary>
    [JsonPropertyName("cfiEnd")]
    public string CfiEnd { get; init; } = string.Empty;

    /// <summary>
    /// Gets the page number.
    /// </summary>
    [JsonPropertyName("page")]
    public int Page { get; init; }

    /// <summary>
    /// Gets the normalized selection rectangles.
    /// </summary>
    [JsonPropertyName("rects")]
    public IReadOnlyList<double>? Rects { get; init; }

    /// <summary>
    /// Gets the selected text.
    /// </summary>
    [JsonPropertyName("selectedText")]
    public string SelectedText { get; init; } = string.Empty;

    /// <summary>
    /// Gets the note text.
    /// </summary>
    [JsonPropertyName("note")]
    public string Note { get; init; } = string.Empty;

    /// <summary>
    /// Gets the ARGB color value.
    /// </summary>
    [JsonPropertyName("color")]
    public long Color { get; init; }

    /// <summary>
    /// Gets the optional original creation timestamp.
    /// </summary>
    [JsonPropertyName("createdAt")]
    public DateTime? CreatedAt { get; init; }

    /// <summary>
    /// Gets the optional tombstone timestamp (used by sync pushes).
    /// </summary>
    [JsonPropertyName("deletedAt")]
    public DateTime? DeletedAt { get; init; }
}

/// <summary>
/// Annotation representation returned by the plugin API.
/// </summary>
public sealed record AnnotationDto
{
    /// <summary>
    /// Gets the annotation identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    /// <summary>
    /// Gets the owner user identifier.
    /// </summary>
    [JsonPropertyName("userId")]
    public Guid UserId { get; init; }

    /// <summary>
    /// Gets the library item identifier.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the annotation kind using the lowercase wire contract
    /// (<c>highlight</c>, <c>note</c>, <c>bookmark</c>). Stored as a string so
    /// the lowercase value is preserved by any Jellyfin JSON serializer.
    /// </summary>
    [JsonPropertyName("kind")]
    public string Kind { get; init; } = "highlight";

    /// <summary>
    /// Gets the book format.
    /// </summary>
    [JsonPropertyName("format")]
    public string Format { get; init; } = string.Empty;

    /// <summary>
    /// Gets the CFI start locator.
    /// </summary>
    [JsonPropertyName("cfiStart")]
    public string CfiStart { get; init; } = string.Empty;

    /// <summary>
    /// Gets the CFI end locator.
    /// </summary>
    [JsonPropertyName("cfiEnd")]
    public string CfiEnd { get; init; } = string.Empty;

    /// <summary>
    /// Gets the page number.
    /// </summary>
    [JsonPropertyName("page")]
    public int Page { get; init; }

    /// <summary>
    /// Gets the normalized selection rectangles.
    /// </summary>
    [JsonPropertyName("rects")]
    public IReadOnlyList<double> Rects { get; init; } = Array.Empty<double>();

    /// <summary>
    /// Gets the selected text.
    /// </summary>
    [JsonPropertyName("selectedText")]
    public string SelectedText { get; init; } = string.Empty;

    /// <summary>
    /// Gets the note text.
    /// </summary>
    [JsonPropertyName("note")]
    public string Note { get; init; } = string.Empty;

    /// <summary>
    /// Gets the ARGB color value.
    /// </summary>
    [JsonPropertyName("color")]
    public long Color { get; init; }

    /// <summary>
    /// Gets the creation timestamp in UTC.
    /// </summary>
    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; init; }

    /// <summary>
    /// Gets the last server update timestamp in UTC.
    /// </summary>
    [JsonPropertyName("updatedAt")]
    public DateTime UpdatedAt { get; init; }

    /// <summary>
    /// Gets the tombstone timestamp in UTC, if deleted.
    /// </summary>
    [JsonPropertyName("deletedAt")]
    public DateTime? DeletedAt { get; init; }

    /// <summary>
    /// Gets the server revision.
    /// </summary>
    [JsonPropertyName("revision")]
    public int Revision { get; init; }

    /// <summary>
    /// Maps a stored record to its API representation.
    /// </summary>
    /// <param name="record">Stored annotation record.</param>
    /// <returns>API DTO.</returns>
    public static AnnotationDto FromRecord(AnnotationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new AnnotationDto
        {
            Id = record.Id,
            UserId = record.UserId,
            ItemId = record.ItemId,
            Kind = ToWireKind(record.Kind),
            Format = record.Format,
            CfiStart = record.CfiStart,
            CfiEnd = record.CfiEnd,
            Page = record.Page,
            Rects = record.Rects,
            SelectedText = record.SelectedText,
            Note = record.Note,
            Color = record.Color,
            CreatedAt = record.CreatedAt,
            UpdatedAt = record.UpdatedAt,
            DeletedAt = record.DeletedAt,
            Revision = record.Revision
        };
    }

    /// <summary>
    /// Maps an annotation kind to the lowercase wire contract value.
    /// </summary>
    /// <param name="kind">Stored annotation kind.</param>
    /// <returns>Wire string value.</returns>
    public static string ToWireKind(AnnotationKind kind) => kind switch
    {
        AnnotationKind.Highlight => "highlight",
        AnnotationKind.Note => "note",
        AnnotationKind.Bookmark => "bookmark",
        _ => throw new JsonException($"Unsupported annotation kind '{kind}'.")
    };
}

/// <summary>
/// Incremental synchronization request: a batch of client changes and an
/// optional pull cursor.
/// </summary>
public sealed record SyncRequest
{
    /// <summary>
    /// Gets the annotations to upsert (tombstones are represented by a non-null <c>deletedAt</c>).
    /// </summary>
    [JsonPropertyName("changes")]
    public IReadOnlyList<AnnotationUpsertRequest> Changes { get; init; } = Array.Empty<AnnotationUpsertRequest>();

    /// <summary>
    /// Gets the optional UTC timestamp used to pull annotations changed after it.
    /// </summary>
    [JsonPropertyName("since")]
    public DateTime? Since { get; init; }

    /// <summary>
    /// Gets the optional item identifier used to restrict the pulled changes.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string? ItemId { get; init; }
}

/// <summary>
/// Incremental synchronization response.
/// </summary>
public sealed record SyncResponse
{
    /// <summary>
    /// Gets the server UTC timestamp after applying the batch; clients can use it
    /// as the next <c>since</c> cursor.
    /// </summary>
    [JsonPropertyName("serverTime")]
    public DateTime ServerTime { get; init; }

    /// <summary>
    /// Gets the number of changes applied from the request.
    /// </summary>
    [JsonPropertyName("applied")]
    public int Applied { get; init; }

    /// <summary>
    /// Gets the user annotations updated after <c>since</c>, including tombstones.
    /// </summary>
    [JsonPropertyName("annotations")]
    public IReadOnlyList<AnnotationDto> Annotations { get; init; } = Array.Empty<AnnotationDto>();
}

