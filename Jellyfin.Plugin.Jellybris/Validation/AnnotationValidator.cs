using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Validation;

/// <summary>
/// Centralized validation and size limits for annotation API payloads.
/// </summary>
public static class AnnotationValidator
{
    /// <summary>
    /// Maximum length of a note.
    /// </summary>
    public const int MaxNoteLength = 10_000;

    /// <summary>
    /// Maximum length of selected text.
    /// </summary>
    public const int MaxSelectedTextLength = 10_000;

    /// <summary>
    /// Maximum length of each EPUB CFI locator.
    /// </summary>
    public const int MaxCfiLength = 512;

    /// <summary>
    /// Maximum length of the book format identifier.
    /// </summary>
    public const int MaxFormatLength = 32;

    /// <summary>
    /// Maximum page number accepted.
    /// </summary>
    public const int MaxPage = 1_000_000;

    /// <summary>
    /// Maximum number of double values in <c>rects</c> (four values per rectangle).
    /// </summary>
    public const int MaxRectValues = 4_000;

    /// <summary>
    /// Maximum number of changes accepted in one <c>Sync</c> batch.
    /// </summary>
    public const int MaxChangesPerSync = 500;

    /// <summary>
    /// Validates an upsert/update annotation request.
    /// </summary>
    /// <param name="request">Request payload.</param>
    /// <returns>An error message, or null when valid.</returns>
    public static string? ValidateUpsertRequest(AnnotationUpsertRequest? request)
    {
        if (request is null)
        {
            return "Request body is required.";
        }

        if (!IsValidGuid(request.Id))
        {
            return "id is required and must be a valid UUID.";
        }

        if (!IsValidGuid(request.ItemId))
        {
            return "itemId is required and must be a valid GUID.";
        }

        if (string.IsNullOrWhiteSpace(request.Format))
        {
            return "format is required.";
        }

        var format = request.Format.Trim();
        if (format.Length > MaxFormatLength)
        {
            return $"format must be at most {MaxFormatLength} characters.";
        }

        if (!format.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
        {
            return "format contains unsupported characters.";
        }

        if (!Enum.IsDefined(request.Kind))
        {
            return "kind is not supported.";
        }

        if (request.Page < 0)
        {
            return "page must be zero or greater.";
        }

        if (request.Page > MaxPage)
        {
            return $"page must be at most {MaxPage}.";
        }

        var cfiStartError = ValidateCfi(request.CfiStart, "cfiStart");
        if (cfiStartError is not null)
        {
            return cfiStartError;
        }

        var cfiEndError = ValidateCfi(request.CfiEnd, "cfiEnd");
        if (cfiEndError is not null)
        {
            return cfiEndError;
        }

        var selectedText = request.SelectedText ?? string.Empty;
        if (selectedText.Length > MaxSelectedTextLength)
        {
            return $"selectedText must be at most {MaxSelectedTextLength} characters.";
        }

        if (ContainsDisallowedTextControlChars(selectedText))
        {
            return "selectedText contains unsupported control characters.";
        }

        var note = request.Note ?? string.Empty;
        if (note.Length > MaxNoteLength)
        {
            return $"note must be at most {MaxNoteLength} characters.";
        }

        if (ContainsDisallowedTextControlChars(note))
        {
            return "note contains unsupported control characters.";
        }

        return ValidateRects(request.Rects);
    }

    /// <summary>
    /// Validates an incremental synchronization request and every change in it.
    /// </summary>
    /// <param name="request">Sync request payload.</param>
    /// <param name="maxChanges">Optional configured limit overriding <see cref="MaxChangesPerSync"/>.</param>
    /// <returns>An error message, or null when valid.</returns>
    public static string? ValidateSyncRequest(SyncRequest? request, int? maxChanges = null)
    {
        if (request is null)
        {
            return "Request body is required.";
        }

        if (request.Changes is null)
        {
            return "changes must be an array.";
        }

        var limit = maxChanges is > 0 ? maxChanges.Value : MaxChangesPerSync;
        if (request.Changes.Count > limit)
        {
            return $"changes must contain at most {limit} items.";
        }

        if (request.ItemId is not null && !IsValidGuid(request.ItemId))
        {
            return "itemId must be a valid GUID when provided.";
        }

        for (var index = 0; index < request.Changes.Count; index++)
        {
            var error = ValidateUpsertRequest(request.Changes[index]);
            if (error is not null)
            {
                return $"changes[{index}]: {error}";
            }
        }

        return null;
    }

    /// <summary>
    /// Checks whether a value is a non-empty GUID/UUID string.
    /// </summary>
    /// <param name="value">Value to check.</param>
    /// <returns>True when valid and not empty.</returns>
    public static bool IsValidGuid(string? value) =>
        Guid.TryParse(value?.Trim(), out var parsed) && parsed != Guid.Empty;

    /// <summary>
    /// Normalizes a GUID/UUID string to lowercase hyphenated form.
    /// </summary>
    /// <param name="value">Valid GUID/UUID string.</param>
    /// <returns>Normalized lowercase GUID.</returns>
    public static string NormalizeGuid(string value) => Guid.Parse(value.Trim()).ToString("D");

    private static string? ValidateCfi(string? value, string fieldName)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (value.Length > MaxCfiLength)
        {
            return $"{fieldName} must be at most {MaxCfiLength} characters.";
        }

        if (value.Any(char.IsControl))
        {
            return $"{fieldName} contains unsupported control characters.";
        }

        return null;
    }

    private static string? ValidateRects(IReadOnlyList<double>? rects)
    {
        if (rects is null || rects.Count == 0)
        {
            return null;
        }

        if (rects.Count > MaxRectValues)
        {
            return $"rects must contain at most {MaxRectValues} values.";
        }

        if (rects.Count % 4 != 0)
        {
            return "rects must contain groups of four values [left, top, right, bottom].";
        }

        for (var index = 0; index < rects.Count; index++)
        {
            var value = rects[index];
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0d || value > 1d)
            {
                return $"rects[{index}] must be a finite number between 0 and 1.";
            }
        }

        return null;
    }

    private static bool ContainsDisallowedTextControlChars(string value) =>
        value.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t');
}
