using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Validation;

/// <summary>
/// Validation and size limits for favorite payloads.
/// </summary>
public static class FavoriteValidator
{
    /// <summary>
    /// Maximum number of favorite entries accepted in one batch request.
    /// </summary>
    public const int MaxBatchSize = 100;

    /// <summary>
    /// Maximum length of a device identifier.
    /// </summary>
    public const int MaxDeviceIdLength = 128;

    /// <summary>
    /// Validates a single favorite update request.
    /// </summary>
    /// <param name="request">Request payload.</param>
    /// <returns>An error message, or null when valid.</returns>
    public static string? Validate(FavoriteUpdateRequest? request)
    {
        if (request is null)
        {
            return "Request body is required.";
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

        if (request.UpdatedAt is not null && request.UpdatedAt.Value == default)
        {
            return "updatedAt must be a valid timestamp when provided.";
        }

        return null;
    }

    /// <summary>
    /// Validates a batch favorite request: non-null array of at most 100
    /// entries, every entry with a valid unique <c>itemId</c> and valid fields.
    /// </summary>
    /// <param name="request">Batch request payload.</param>
    /// <returns>An error message, or null when valid.</returns>
    public static string? ValidateBatch(FavoriteBatchRequest? request)
    {
        if (request is null)
        {
            return "Request body is required.";
        }

        if (request.Changes is null)
        {
            return "changes must be an array.";
        }

        if (request.Changes.Count > MaxBatchSize)
        {
            return $"changes must contain at most {MaxBatchSize} items.";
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
}
