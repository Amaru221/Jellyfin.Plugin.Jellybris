using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Structured error body returned by plugin endpoints for validation and
/// business errors that carry a response body.
/// </summary>
public sealed record ApiErrorResponse
{
    /// <summary>
    /// Gets the machine-readable error code (for example <c>validation_error</c> or <c>not_found</c>).
    /// </summary>
    [JsonPropertyName("code")]
    public string Code { get; init; } = string.Empty;

    /// <summary>
    /// Gets the human-readable error message.
    /// </summary>
    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}
