namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Persisted annotation owned by one Jellyfin user.
/// </summary>
public sealed record AnnotationRecord
{
    /// <summary>
    /// Gets the client-generated stable identifier (UUID).
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Gets the Jellyfin user identifier that owns the annotation.
    /// </summary>
    public Guid UserId { get; init; }

    /// <summary>
    /// Gets the Jellyfin library item identifier (book/comic/audiobook).
    /// </summary>
    public required string ItemId { get; init; }

    /// <summary>
    /// Gets the annotation kind.
    /// </summary>
    public AnnotationKind Kind { get; init; }

    /// <summary>
    /// Gets the book format (epub, pdf, cbz, cbr, ...).
    /// </summary>
    public string Format { get; init; } = string.Empty;

    /// <summary>
    /// Gets the EPUB CFI start locator.
    /// </summary>
    public string CfiStart { get; init; } = string.Empty;

    /// <summary>
    /// Gets the EPUB CFI end locator.
    /// </summary>
    public string CfiEnd { get; init; } = string.Empty;

    /// <summary>
    /// Gets the page number for PDF/comic annotations (0 when not applicable).
    /// </summary>
    public int Page { get; init; }

    /// <summary>
    /// Gets the normalized selection rectangles <c>[left, top, right, bottom, ...]</c>.
    /// </summary>
    public IReadOnlyList<double> Rects { get; init; } = Array.Empty<double>();

    /// <summary>
    /// Gets the selected text, if any.
    /// </summary>
    public string SelectedText { get; init; } = string.Empty;

    /// <summary>
    /// Gets the note text, if any.
    /// </summary>
    public string Note { get; init; } = string.Empty;

    /// <summary>
    /// Gets the ARGB color value (for example <c>0xFFFFEB3B</c>).
    /// </summary>
    public long Color { get; init; }

    /// <summary>
    /// Gets the creation timestamp in UTC.
    /// </summary>
    public DateTime CreatedAt { get; init; }

    /// <summary>
    /// Gets the last server update timestamp in UTC.
    /// </summary>
    public DateTime UpdatedAt { get; init; }

    /// <summary>
    /// Gets the soft-delete tombstone timestamp in UTC, if deleted.
    /// </summary>
    public DateTime? DeletedAt { get; init; }

    /// <summary>
    /// Gets the monotonic per-annotation server revision.
    /// </summary>
    public int Revision { get; init; }
}
