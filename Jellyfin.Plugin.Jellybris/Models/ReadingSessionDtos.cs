using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Client payload to start a reading session for one library item.
/// </summary>
public sealed record StartReadingSessionRequest
{
    /// <summary>
    /// Gets the Jellyfin library item identifier (GUID) being read.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the optional identifier of the device starting the session.
    /// </summary>
    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; init; }
}

/// <summary>
/// Reading session representation returned by the plugin API.
/// </summary>
public sealed record ReadingSessionDto
{
    /// <summary>
    /// Gets the session identifier.
    /// </summary>
    [JsonPropertyName("sessionId")]
    public Guid SessionId { get; init; }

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
    /// Gets the device identifier that started the session.
    /// </summary>
    [JsonPropertyName("deviceId")]
    public string DeviceId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the server timestamp when the session started in UTC.
    /// </summary>
    [JsonPropertyName("startedAt")]
    public DateTime StartedAt { get; init; }

    /// <summary>
    /// Gets the server timestamp of the last activity in UTC.
    /// </summary>
    [JsonPropertyName("lastActivityAt")]
    public DateTime LastActivityAt { get; init; }

    /// <summary>
    /// Gets the server timestamp when the session was closed in UTC, or null
    /// while active.
    /// </summary>
    [JsonPropertyName("endedAt")]
    public DateTime? EndedAt { get; init; }

    /// <summary>
    /// Gets the closed reading duration in whole seconds; 0 while active.
    /// </summary>
    [JsonPropertyName("durationSeconds")]
    public long DurationSeconds { get; init; }

    /// <summary>
    /// Gets the lifecycle status: <c>active</c>, <c>ended</c> or
    /// <c>timed_out</c>.
    /// </summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    /// <summary>
    /// Maps a stored record to its API representation.
    /// </summary>
    /// <param name="record">Stored reading session record.</param>
    /// <returns>API DTO.</returns>
    public static ReadingSessionDto FromRecord(ReadingSessionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new ReadingSessionDto
        {
            SessionId = record.Id,
            UserId = record.UserId,
            ItemId = record.ItemId,
            DeviceId = record.DeviceId,
            StartedAt = record.StartedAt,
            LastActivityAt = record.LastActivityAt,
            EndedAt = record.EndedAt,
            DurationSeconds = record.DurationSeconds,
            Status = ToContractStatus(record.Status)
        };
    }

    /// <summary>
    /// Maps a session status to its stable lowercase API value.
    /// </summary>
    /// <param name="status">Session status.</param>
    /// <returns>Contract status string.</returns>
    public static string ToContractStatus(ReadingSessionStatus status) => status switch
    {
        ReadingSessionStatus.Active => "active",
        ReadingSessionStatus.Ended => "ended",
        ReadingSessionStatus.TimedOut => "timed_out",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported reading session status.")
    };
}
