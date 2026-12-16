using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Validation;

/// <summary>
/// Validation and size limits for opaque client data blob payloads. Validation
/// only checks that the payload is well-formed JSON within limits; it never
/// inspects its semantics.
/// </summary>
public static class ClientDataBlobValidator
{
    /// <summary>
    /// Maximum UTF-8 size in bytes of the literal JSON payload.
    /// </summary>
    public const int MaxBlobBytes = 64 * 1024;

    /// <summary>
    /// Maximum length of a device identifier.
    /// </summary>
    public const int MaxDeviceIdLength = 128;

    /// <summary>
    /// Maximum number of blob entries accepted in one batch request.
    /// </summary>
    public const int MaxBatchSize = 100;

    /// <summary>
    /// Validates a client data blob update request.
    /// </summary>
    /// <param name="request">Request payload.</param>
    /// <param name="maxBlobBytes">Optional configured limit overriding <see cref="MaxBlobBytes"/>.</param>
    /// <returns>An error message, or null when valid.</returns>
    public static string? Validate(ClientDataBlobUpdateRequest? request, int? maxBlobBytes = null)
    {
        if (request is null)
        {
            return "Request body is required.";
        }

        if (request.Data is null ||
            request.Data.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return "data is required and must be a non-null JSON value.";
        }

        var limit = maxBlobBytes is > 0 ? maxBlobBytes.Value : MaxBlobBytes;
        var rawJson = request.Data.Value.GetRawText();
        if (Encoding.UTF8.GetByteCount(rawJson) > limit)
        {
            return $"data must be at most {limit} UTF-8 bytes.";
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
    /// Validates a batch client data blob request: non-null array of at most
    /// 100 entries, every entry with a valid unique <c>itemId</c> and valid
    /// blob fields.
    /// </summary>
    /// <param name="request">Batch request payload.</param>
    /// <param name="maxBatchSize">Optional configured limit overriding <see cref="MaxBatchSize"/>.</param>
    /// <param name="maxBlobBytes">Optional configured limit overriding <see cref="MaxBlobBytes"/>.</param>
    /// <returns>An error message, or null when valid.</returns>
    public static string? ValidateBatch(
        ClientDataBlobBatchRequest? request,
        int? maxBatchSize = null,
        int? maxBlobBytes = null)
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

            var error = Validate(entry, maxBlobBytes);
            if (error is not null)
            {
                return $"changes[{index}]: {error}";
            }
        }

        return null;
    }
}
