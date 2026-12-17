using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Client payload to mark or unmark the authenticated user's favorite flag for
/// one library item.
/// </summary>
public record FavoriteUpdateRequest
{
    /// <summary>
    /// Gets whether the item should be a favorite.
    /// </summary>
    [JsonPropertyName("isFavorite")]
    public bool IsFavorite { get; init; }

    /// <summary>
    /// Gets the optional identifier of the device that produced the change.
    /// </summary>
    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; init; }

    /// <summary>
    /// Gets the client change timestamp. When an existing server record has a
    /// newer timestamp, the server returns <c>409 Conflict</c> with its current
    /// state so the client can reconcile without losing the latest toggle.
    /// </summary>
    [JsonPropertyName("updatedAt")]
    public DateTime? UpdatedAt { get; init; }
}

/// <summary>
/// One favorite change inside a batch request.
/// </summary>
public sealed record FavoriteBatchEntry : FavoriteUpdateRequest
{
    /// <summary>
    /// Gets the Jellyfin library item identifier (GUID) to update.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string ItemId { get; init; } = string.Empty;
}

/// <summary>
/// Request payload to update favorite state for up to 100 items in one call.
/// </summary>
public sealed record FavoriteBatchRequest
{
    /// <summary>
    /// Gets the favorite changes to apply.
    /// </summary>
    [JsonPropertyName("changes")]
    public IReadOnlyList<FavoriteBatchEntry> Changes { get; init; } =
        Array.Empty<FavoriteBatchEntry>();
}

/// <summary>
/// Per-item outcome of a batch favorite update.
/// </summary>
public sealed record FavoriteBatchResult
{
    /// <summary>
    /// Gets the normalized library item identifier.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets whether the incoming change was rejected as stale.
    /// </summary>
    [JsonPropertyName("conflict")]
    public bool Conflict { get; init; }

    /// <summary>
    /// Gets the saved favorite, or the current server state on conflict.
    /// </summary>
    [JsonPropertyName("favorite")]
    public FavoriteDto Favorite { get; init; } = new();
}

/// <summary>
/// Batch favorite update response. Conflicts are reported per item without
/// discarding the valid changes in the same batch.
/// </summary>
public sealed record FavoriteBatchResponse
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
    public IReadOnlyList<FavoriteBatchResult> Results { get; init; } =
        Array.Empty<FavoriteBatchResult>();
}

/// <summary>
/// Favorite representation returned by the plugin API.
/// </summary>
public sealed record FavoriteDto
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
    /// Gets whether the item is a favorite.
    /// </summary>
    [JsonPropertyName("isFavorite")]
    public bool IsFavorite { get; init; }

    /// <summary>
    /// Gets the device that produced the last change.
    /// </summary>
    [JsonPropertyName("deviceId")]
    public string DeviceId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the client timestamp of the last change.
    /// </summary>
    [JsonPropertyName("updatedAt")]
    public DateTime UpdatedAt { get; init; }

    /// <summary>
    /// Gets the last server update timestamp.
    /// </summary>
    [JsonPropertyName("serverUpdatedAt")]
    public DateTime ServerUpdatedAt { get; init; }

    /// <summary>
    /// Gets the monotonic server revision.
    /// </summary>
    [JsonPropertyName("revision")]
    public int Revision { get; init; }

    /// <summary>
    /// Maps a persisted record to its API representation.
    /// </summary>
    /// <param name="record">Persisted favorite record.</param>
    /// <returns>API DTO.</returns>
    public static FavoriteDto FromRecord(FavoriteRecord record) => new()
    {
        UserId = record.UserId,
        ItemId = record.ItemId,
        IsFavorite = record.IsFavorite,
        DeviceId = record.DeviceId,
        UpdatedAt = record.UpdatedAt,
        ServerUpdatedAt = record.ServerUpdatedAt,
        Revision = record.Revision
    };
}

/// <summary>
/// Full list of favorite records (including unfavorited tombstones) for a user.
/// </summary>
public sealed record FavoriteListResponse
{
    /// <summary>
    /// Gets the favorite records ordered by client timestamp.
    /// </summary>
    [JsonPropertyName("items")]
    public IReadOnlyList<FavoriteDto> Items { get; init; } = Array.Empty<FavoriteDto>();
}
