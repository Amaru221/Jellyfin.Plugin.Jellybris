using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Validation;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class ClientDataBlobValidatorTests
{
    [Fact]
    public void Validate_AcceptsAnyNonNullJsonValue()
    {
        Assert.Null(ClientDataBlobValidator.Validate(NewRequest("""{"theme":"sepia"}""")));
        Assert.Null(ClientDataBlobValidator.Validate(NewRequest("""[1, 2, 3]""")));
        Assert.Null(ClientDataBlobValidator.Validate(NewRequest("\"text\"")));
        Assert.Null(ClientDataBlobValidator.Validate(NewRequest("42")));
        Assert.Null(ClientDataBlobValidator.Validate(NewRequest("true")));
        Assert.Null(ClientDataBlobValidator.Validate(new ClientDataBlobUpdateRequest
        {
            Data = Parse("""{"nested":{"a":[1,2,3]}}"""),
            DeviceId = " phone-1 ",
            UpdatedAt = DateTime.UtcNow
        }));
    }

    [Fact]
    public void Validate_RejectsNullRequestMissingOrNullData()
    {
        Assert.NotNull(ClientDataBlobValidator.Validate(null));
        Assert.NotNull(ClientDataBlobValidator.Validate(new ClientDataBlobUpdateRequest()));
        Assert.NotNull(ClientDataBlobValidator.Validate(new ClientDataBlobUpdateRequest
        {
            Data = Parse("null")
        }));
    }

    [Fact]
    public void Validate_DoesNotInspectJsonSemanticsAndPreservesArbitraryShape()
    {
        const string raw = """{"password":"literal text","z":1,"a":[{"nested":true}]}""";
        var request = NewRequest(raw);

        Assert.Null(ClientDataBlobValidator.Validate(request));
        Assert.Equal(raw, request.Data!.Value.GetRawText());
    }

    [Fact]
    public void Validate_EnforcesBlobSizeLimitInUtf8Bytes()
    {
        var exactPayload = new string('a', ClientDataBlobValidator.MaxBlobBytes - 2);
        var exactJson = JsonSerializer.Serialize(exactPayload);
        Assert.Equal(ClientDataBlobValidator.MaxBlobBytes, Encoding.UTF8.GetByteCount(exactJson));
        Assert.Null(ClientDataBlobValidator.Validate(NewRequest(exactJson)));

        var tooLargeJson = JsonSerializer.Serialize(new string('a', ClientDataBlobValidator.MaxBlobBytes - 1));
        var error = ClientDataBlobValidator.Validate(NewRequest(tooLargeJson));
        Assert.NotNull(error);
        Assert.Contains("65536", error);

        var multibyteJson = JsonSerializer.Serialize(new string('é', ClientDataBlobValidator.MaxBlobBytes / 2));
        Assert.True(Encoding.UTF8.GetByteCount(multibyteJson) > ClientDataBlobValidator.MaxBlobBytes);
        Assert.NotNull(ClientDataBlobValidator.Validate(NewRequest(multibyteJson)));
    }

    [Fact]
    public void Validate_RejectsInvalidDeviceIdAndUpdatedAt()
    {
        Assert.NotNull(ClientDataBlobValidator.Validate(new ClientDataBlobUpdateRequest
        {
            Data = Parse("{}"),
            DeviceId = new string('d', ClientDataBlobValidator.MaxDeviceIdLength + 1)
        }));
        Assert.NotNull(ClientDataBlobValidator.Validate(new ClientDataBlobUpdateRequest
        {
            Data = Parse("{}"),
            DeviceId = "bad\u0007device"
        }));
        Assert.NotNull(ClientDataBlobValidator.Validate(new ClientDataBlobUpdateRequest
        {
            Data = Parse("{}"),
            UpdatedAt = default(DateTime)
        }));
        Assert.Null(ClientDataBlobValidator.Validate(new ClientDataBlobUpdateRequest
        {
            Data = Parse("{}"),
            UpdatedAt = null
        }));
    }

    [Fact]
    public void ValidateBatch_AcceptsEmptyAndMaximumSizedValidBatch()
    {
        Assert.Null(ClientDataBlobValidator.ValidateBatch(new ClientDataBlobBatchRequest()));

        var entries = Enumerable.Range(0, ClientDataBlobValidator.MaxBatchSize)
            .Select(_ => NewEntry(Guid.NewGuid(), """{"ok":true}"""))
            .ToArray();
        Assert.Null(ClientDataBlobValidator.ValidateBatch(new ClientDataBlobBatchRequest { Changes = entries }));
    }

    [Fact]
    public void ValidateBatch_RejectsNullRequestNullChangesAndTooManyEntries()
    {
        Assert.NotNull(ClientDataBlobValidator.ValidateBatch(null));
        Assert.NotNull(ClientDataBlobValidator.ValidateBatch(new ClientDataBlobBatchRequest
        {
            Changes = null!
        }));

        var tooMany = Enumerable.Range(0, ClientDataBlobValidator.MaxBatchSize + 1)
            .Select(_ => NewEntry(Guid.NewGuid(), "{}"))
            .ToArray();
        var error = ClientDataBlobValidator.ValidateBatch(new ClientDataBlobBatchRequest { Changes = tooMany });
        Assert.NotNull(error);
        Assert.Contains("at most 100", error);
    }

    [Fact]
    public void ValidateBatch_RejectsInvalidAndDuplicateItemIds()
    {
        Assert.NotNull(ClientDataBlobValidator.ValidateBatch(new ClientDataBlobBatchRequest
        {
            Changes = new[] { NewEntry("not-a-guid", "{}") }
        }));
        Assert.NotNull(ClientDataBlobValidator.ValidateBatch(new ClientDataBlobBatchRequest
        {
            Changes = new[] { NewEntry(Guid.Empty.ToString("D"), "{}") }
        }));
        Assert.NotNull(ClientDataBlobValidator.ValidateBatch(new ClientDataBlobBatchRequest
        {
            Changes = new[] { NewEntry("", "{}") }
        }));

        var itemId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var duplicateError = ClientDataBlobValidator.ValidateBatch(new ClientDataBlobBatchRequest
        {
            Changes = new[]
            {
                NewEntry(itemId.ToString("D"), "{}"),
                NewEntry(itemId.ToString("D").ToUpperInvariant(), """{"second":true}""")
            }
        });
        Assert.NotNull(duplicateError);
        Assert.Contains("duplicated", duplicateError);
    }

    [Fact]
    public void ValidateBatch_RejectsNullEntryAndInvalidInnerBlob()
    {
        Assert.NotNull(ClientDataBlobValidator.ValidateBatch(new ClientDataBlobBatchRequest
        {
            Changes = new ClientDataBlobBatchEntry[] { null! }
        }));

        var nullDataError = ClientDataBlobValidator.ValidateBatch(new ClientDataBlobBatchRequest
        {
            Changes = new[] { new ClientDataBlobBatchEntry { ItemId = Guid.NewGuid().ToString("D") } }
        });
        Assert.NotNull(nullDataError);
        Assert.StartsWith("changes[0]:", nullDataError);

        var oversized = JsonSerializer.Serialize(new string('x', ClientDataBlobValidator.MaxBlobBytes));
        var oversizedError = ClientDataBlobValidator.ValidateBatch(new ClientDataBlobBatchRequest
        {
            Changes = new[] { NewEntry(Guid.NewGuid(), oversized) }
        });
        Assert.NotNull(oversizedError);
        Assert.StartsWith("changes[0]:", oversizedError);
    }

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static ClientDataBlobUpdateRequest NewRequest(string json) => new()
    {
        Data = Parse(json)
    };

    private static ClientDataBlobBatchEntry NewEntry(Guid itemId, string json) =>
        NewEntry(itemId.ToString("D"), json);

    private static ClientDataBlobBatchEntry NewEntry(string itemId, string json) => new()
    {
        ItemId = itemId,
        Data = Parse(json)
    };
}
