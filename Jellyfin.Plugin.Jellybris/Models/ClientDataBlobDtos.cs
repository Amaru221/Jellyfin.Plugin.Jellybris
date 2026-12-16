using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Client payload to create or update an opaque JSON data blob for one library
/// item. The user identifier always comes from the authenticated Jellyfin
/// identity. Clients must not store secrets in the blob.
/// </summary>
public record ClientDataBlobUpdateRequest
{
    /// <summary>
    /// Gets the opaque JSON payload. Any non-null JSON value is accepted and
    /// stored literally; the server does not inspect its semantics.
    /// </summary>
    [JsonPropertyName("data")]
    public JsonElement? Data { get; init; }

    /// <summary>
    /// Gets the optional identifier of the device that produced this update.
    /// </summary>
    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; init; }

    /// <summary>
    /// Gets the client timestamp of the last local modification. When an
    /// existing server blob has a newer <c>updatedAt</c>, the server returns a
    /// conflict with its current state instead of overwriting newer data.
    /// When omitted or null, the server clock is used.
    /// </summary>
    [JsonPropertyName("updatedAt")]
    public DateTime? UpdatedAt { get; init; }
}

/// <summary>
/// One client data blob update inside a batch. It carries the same payload as
/// the single-item request plus the target library item identifier.
/// </summary>
public sealed record ClientDataBlobBatchEntry : ClientDataBlobUpdateRequest
{
    /// <summary>
    /// Gets the Jellyfin library item identifier (GUID) to update.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string ItemId { get; init; } = string.Empty;
}

/// <summary>
/// Request payload to update up to 100 client data blobs in one call.
/// </summary>
public sealed record ClientDataBlobBatchRequest
{
    /// <summary>
    /// Gets the blob changes to apply. Item identifiers must be valid,
    /// non-empty, unique GUIDs within the batch.
    /// </summary>
    [JsonPropertyName("changes")]
    public IReadOnlyList<ClientDataBlobBatchEntry> Changes { get; init; } =
        Array.Empty<ClientDataBlobBatchEntry>();
}

/// <summary>
/// Client data blob representation returned by the plugin API.
/// </summary>
public sealed record ClientDataBlobDto
{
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
    /// Gets the opaque JSON payload stored literally by the server.
    /// </summary>
    [JsonPropertyName("data")]
    public JsonElement Data { get; init; }

    /// <summary>
    /// Gets the device identifier associated with the last update.
    /// </summary>
    [JsonPropertyName("deviceId")]
    public string DeviceId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the client modification timestamp used for conflict detection.
    /// </summary>
    [JsonPropertyName("updatedAt")]
    public DateTime UpdatedAt { get; init; }

    /// <summary>
    /// Gets the last server write timestamp in UTC.
    /// </summary>
    [JsonPropertyName("serverUpdatedAt")]
    public DateTime ServerUpdatedAt { get; init; }

    /// <summary>
    /// Gets the monotonic server revision.
    /// </summary>
    [JsonPropertyName("revision")]
    public int Revision { get; init; }

    /// <summary>
    /// Maps a stored record to its API representation.
    /// </summary>
    /// <param name="record">Stored client data blob record.</param>
    /// <returns>API DTO.</returns>
    public static ClientDataBlobDto FromRecord(ClientDataBlobRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        using var document = JsonDocument.Parse(record.Data);
        return new ClientDataBlobDto
        {
            UserId = record.UserId,
            ItemId = record.ItemId,
            Data = document.RootElement.Clone(),
            DeviceId = record.DeviceId,
            UpdatedAt = record.UpdatedAt,
            ServerUpdatedAt = record.ServerUpdatedAt,
            Revision = record.Revision
        };
    }
}

/// <summary>
/// Per-item outcome of a batch client data blob update.
/// </summary>
public sealed record ClientDataBlobBatchResult
{
    /// <summary>
    /// Gets the normalized library item identifier.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets whether the incoming change was rejected as stale. When true,
    /// <see cref="Blob"/> contains the current server state.
    /// </summary>
    [JsonPropertyName("conflict")]
    public bool Conflict { get; init; }

    /// <summary>
    /// Gets the saved blob, or the current server blob on conflict.
    /// </summary>
    [JsonPropertyName("blob")]
    public ClientDataBlobDto Blob { get; init; } = new();
}

/// <summary>
/// Batch client data blob update response. Conflicts are reported per item
/// without discarding the valid changes in the same batch.
/// </summary>
public sealed record ClientDataBlobBatchResponse
{
    /// <summary>
    /// Gets the number of non-conflicting changes saved by the server.
    /// </summary>
    [JsonPropertyName("applied")]
    public int Applied { get; init; }

    /// <summary>
    /// Gets the number of changes rejected as stale conflicts.
    /// </summary>
    [JsonPropertyName("conflicts")]
    public int Conflicts { get; init; }

    /// <summary>
    /// Gets the per-item outcomes in the same order as the request changes.
    /// </summary>
    [JsonPropertyName("results")]
    public IReadOnlyList<ClientDataBlobBatchResult> Results { get; init; } =
        Array.Empty<ClientDataBlobBatchResult>();
}
