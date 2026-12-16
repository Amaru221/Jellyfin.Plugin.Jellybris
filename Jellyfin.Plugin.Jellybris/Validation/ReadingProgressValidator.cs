using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Validation;

/// <summary>
/// Validation and size limits for reading progress payloads.
/// </summary>
public static class ReadingProgressValidator
{
    /// <summary>
    /// Maximum length of the opaque position token.
    /// </summary>
    public const int MaxPositionLength = 1024;

    /// <summary>
    /// Maximum length of a chapter title.
    /// </summary>
    public const int MaxChapterTitleLength = 500;

    /// <summary>
    /// Maximum length of a device identifier.
    /// </summary>
    public const int MaxDeviceIdLength = 128;

    /// <summary>
    /// Maximum accepted page/chapter number.
    /// </summary>
    public const int MaxCounter = 1_000_000;

    /// <summary>
    /// Maximum number of progress entries accepted in one batch request.
    /// </summary>
    public const int MaxBatchSize = 100;

    /// <summary>
    /// Validates a reading progress update request.
    /// </summary>
    /// <param name="request">Request payload.</param>
    /// <returns>An error message, or null when valid.</returns>
    public static string? Validate(ReadingProgressUpdateRequest? request)
    {
        if (request is null)
        {
            return "Request body is required.";
        }

        if (double.IsNaN(request.Percentage) || double.IsInfinity(request.Percentage) ||
            request.Percentage < 0d || request.Percentage > 100d)
        {
            return "percentage must be a finite number between 0 and 100.";
        }

        var position = request.Position?.Trim() ?? string.Empty;
        if (position.Length > MaxPositionLength)
        {
            return $"position must be at most {MaxPositionLength} characters.";
        }

        if (position.Any(char.IsControl))
        {
            return "position contains unsupported control characters.";
        }

        var pagesError = ValidatePagePair(request.CurrentPage, request.TotalPages, "currentPage", "totalPages");
        if (pagesError is not null)
        {
            return pagesError;
        }

        if (request.ChapterIndex < 0 || request.ChapterIndex > MaxCounter)
        {
            return $"chapterIndex must be between 0 and {MaxCounter}.";
        }

        var chapterTitle = request.ChapterTitle?.Trim() ?? string.Empty;
        if (chapterTitle.Length > MaxChapterTitleLength)
        {
            return $"chapterTitle must be at most {MaxChapterTitleLength} characters.";
        }

        if (ContainsDisallowedTextControlChars(chapterTitle))
        {
            return "chapterTitle contains unsupported control characters.";
        }

        var chapterPagesError = ValidatePagePair(
            request.PageInChapter,
            request.TotalPagesInChapter,
            "pageInChapter",
            "totalPagesInChapter");
        if (chapterPagesError is not null)
        {
            return chapterPagesError;
        }

        var deviceId = request.DeviceId?.Trim() ?? string.Empty;
        if (deviceId.Length > MaxDeviceIdLength)
        {
            return $"deviceId must be at most {MaxDeviceIdLength} characters.";
        }

        if (deviceId.Any(char.IsControl))
        {
            return "deviceId contains unsupported control characters.";
        }

        if (request.LastReadAt is not null && request.LastReadAt.Value == default)
        {
            return "lastReadAt must be a valid timestamp when provided.";
        }

        return null;
    }

    /// <summary>
    /// Validates a batch progress request: non-null array of at most 100
    /// entries, every entry with a valid unique <c>itemId</c> and valid
    /// progress fields.
    /// </summary>
    /// <param name="request">Batch request payload.</param>
    /// <param name="maxBatchSize">Optional configured limit overriding <see cref="MaxBatchSize"/>.</param>
    /// <returns>An error message, or null when valid.</returns>
    public static string? ValidateBatch(ReadingProgressBatchRequest? request, int? maxBatchSize = null)
    {
        if (request is null)
        {
            return "Request body is required.";
        }

        if (request.Changes is null)
        {
            return "changes must be an array.";
        }

        var limit = maxBatchSize is > 0 ? maxBatchSize.Value : MaxBatchSize;
        if (request.Changes.Count > limit)
        {
            return $"changes must contain at most {limit} items.";
        }

        var seenItemIds = new HashSet<Guid>();
        for (var index = 0; index < request.Changes.Count; index++)
        {
            var entry = request.Changes[index];
            if (entry is null)
            {
                return $"changes[{index}]: entry is required.";
            }

            if (!AnnotationValidator.IsValidGuid(entry.ItemId))
            {
                return $"changes[{index}]: itemId must be a valid GUID.";
            }

            var itemGuid = Guid.Parse(entry.ItemId.Trim());
            if (!seenItemIds.Add(itemGuid))
            {
                return $"changes[{index}]: itemId is duplicated in the batch.";
            }

            var error = Validate(entry);
            if (error is not null)
            {
                return $"changes[{index}]: {error}";
            }
        }

        return null;
    }

    private static string? ValidatePagePair(int current, int total, string currentName, string totalName)
    {
        if (current < 0 || current > MaxCounter)
        {
            return $"{currentName} must be between 0 and {MaxCounter}.";
        }

        if (total < 0 || total > MaxCounter)
        {
            return $"{totalName} must be between 0 and {MaxCounter}.";
        }

        if (total > 0 && current > total)
        {
            return $"{currentName} cannot be greater than {totalName}.";
        }

        return null;
    }

    private static bool ContainsDisallowedTextControlChars(string value) =>
        value.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t');
}
