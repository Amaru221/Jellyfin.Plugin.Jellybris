using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Validation;

/// <summary>
/// Validation and size limits for reading session payloads.
/// </summary>
public static class ReadingSessionValidator
{
    /// <summary>
    /// Maximum length of a device identifier.
    /// </summary>
    public const int MaxDeviceIdLength = 128;

    /// <summary>
    /// Validates a start reading session request.
    /// </summary>
    /// <param name="request">Request payload.</param>
    /// <returns>An error message, or null when valid.</returns>
    public static string? ValidateStart(StartReadingSessionRequest? request)
    {
        if (request is null)
        {
            return "Request body is required.";
        }

        if (!AnnotationValidator.IsValidGuid(request.ItemId))
        {
            return "itemId is required and must be a valid GUID.";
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

        return null;
    }
}
