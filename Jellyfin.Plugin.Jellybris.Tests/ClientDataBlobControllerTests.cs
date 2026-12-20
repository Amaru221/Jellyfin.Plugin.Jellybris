using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Plugin.Jellybris.Controllers;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Jellyfin.Plugin.Jellybris.Validation;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class ClientDataBlobControllerTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid AllowedItem = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid AllowedItem2 = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ForbiddenItem = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public void Controller_HasApiControllerAuthorizeAndExpectedRoutes()
    {
        var type = typeof(BlobsController);
        Assert.NotNull(type.GetCustomAttribute<ApiControllerAttribute>(false));
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>(false));
        var route = type.GetCustomAttribute<RouteAttribute>(false)!;
        Assert.Equal("Jellybris/Blobs", route.Template);

        var get = GetMethod(nameof(BlobsController.Get)).GetCustomAttribute<HttpGetAttribute>(false)!;
        Assert.Equal("{itemId}", get.Template);
        var put = GetMethod(nameof(BlobsController.Put)).GetCustomAttribute<HttpPutAttribute>(false)!;
        Assert.Equal("{itemId}", put.Template);
        var putBatch = GetMethod(nameof(BlobsController.PutBatch)).GetCustomAttribute<HttpPutAttribute>(false)!;
        Assert.Equal("batch", putBatch.Template);
    }

    [Fact]
    public async Task Get_ReturnsStoredBlobOrNotFound()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        var missing = await controller.Get(AllowedItem.ToString("D"));
        var notFound = Assert.IsType<NotFoundObjectResult>(missing.Result);
        var error = Assert.IsType<ApiErrorResponse>(notFound.Value);
        Assert.Equal("not_found", error.Code);

        var saved = AssertOk(await controller.Put(AllowedItem.ToString("D"), NewRequest("""{"theme":"sepia"}""")));
        var loaded = AssertOk(await controller.Get(AllowedItem.ToString("D")));
        Assert.Equal(saved.Revision, loaded.Revision);
        Assert.Equal(saved.UserId, loaded.UserId);
        Assert.Equal(saved.ItemId, loaded.ItemId);
        Assert.Equal(saved.UpdatedAt, loaded.UpdatedAt);
        Assert.Equal(saved.ServerUpdatedAt, loaded.ServerUpdatedAt);
        Assert.Equal(saved.DeviceId, loaded.DeviceId);
        Assert.Equal(saved.Data.GetRawText(), loaded.Data.GetRawText());
    }

    [Fact]
    public async Task GetAndPut_RejectMissingAuthenticationInvalidRouteAndForbiddenItem()
    {
        using var fixture = new ControllerFixture();

        var anonymous = fixture.CreateController(null);
        await AssertFailure<UnauthorizedResult, ClientDataBlobDto>(
            anonymous.Get(AllowedItem.ToString("D")));
        await AssertFailure<UnauthorizedResult, ClientDataBlobDto>(
            anonymous.Put(AllowedItem.ToString("D"), NewRequest("{}")));

        var controller = fixture.CreateController(UserA);
        await AssertFailure<BadRequestObjectResult, ClientDataBlobDto>(controller.Get("not-a-guid"));
        await AssertFailure<BadRequestObjectResult, ClientDataBlobDto>(controller.Get(Guid.Empty.ToString("D")));
        await AssertFailure<BadRequestObjectResult, ClientDataBlobDto>(
            controller.Put("not-a-guid", NewRequest("{}")));
        await AssertFailure<ForbidResult, ClientDataBlobDto>(
            controller.Get(ForbiddenItem.ToString("D")));
        await AssertFailure<ForbidResult, ClientDataBlobDto>(
            controller.Put(ForbiddenItem.ToString("D"), NewRequest("{}")));

        Assert.Null(await fixture.Store.GetBlobAsync(UserA, AllowedItem.ToString("D")));
    }

    [Fact]
    public async Task Put_ValidatesBodyAndReturnsStructuredErrors()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        var nullBody = await AssertFailure<BadRequestObjectResult, ClientDataBlobDto>(
            controller.Put(AllowedItem.ToString("D"), null));
        var nullError = Assert.IsType<ApiErrorResponse>(nullBody.Value);
        Assert.Equal("validation_error", nullError.Code);

        await AssertFailure<BadRequestObjectResult, ClientDataBlobDto>(
            controller.Put(AllowedItem.ToString("D"), new ClientDataBlobUpdateRequest()));
        await AssertFailure<BadRequestObjectResult, ClientDataBlobDto>(
            controller.Put(AllowedItem.ToString("D"), new ClientDataBlobUpdateRequest
            {
                Data = Parse("null")
            }));
        await AssertFailure<BadRequestObjectResult, ClientDataBlobDto>(
            controller.Put(AllowedItem.ToString("D"), new ClientDataBlobUpdateRequest
            {
                Data = Parse("{}"),
                DeviceId = "bad\u0001device"
            }));

        var oversized = JsonSerializer.Serialize(new string('x', ClientDataBlobValidator.MaxBlobBytes));
        await AssertFailure<BadRequestObjectResult, ClientDataBlobDto>(
            controller.Put(AllowedItem.ToString("D"), NewRequest(oversized)));

        Assert.Null(await fixture.Store.GetBlobAsync(UserA, AllowedItem.ToString("D")));
    }

    [Fact]
    public async Task Put_DerivesUserIdFromClaimsStoresLiteralJsonAndIncrementsRevision()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var clientUpdatedAt = fixture.Clock.UtcNow.AddSeconds(-5);
        const string literalJson = """{"z": 1, "a": [2, 3], "quote": "hola"}""";

        var created = AssertOk(await controller.Put(AllowedItem.ToString("D"), new ClientDataBlobUpdateRequest
        {
            Data = Parse(literalJson),
            DeviceId = " device-a ",
            UpdatedAt = clientUpdatedAt
        }));

        Assert.Equal(UserA, created.UserId);
        Assert.Equal(AllowedItem.ToString("D"), created.ItemId);
        Assert.Equal(literalJson, created.Data.GetRawText());
        Assert.Equal("device-a", created.DeviceId);
        Assert.Equal(clientUpdatedAt, created.UpdatedAt);
        Assert.Equal(fixture.Clock.UtcNow, created.ServerUpdatedAt);
        Assert.Equal(1, created.Revision);

        var stored = await fixture.Store.GetBlobAsync(UserA, AllowedItem.ToString("D"));
        Assert.NotNull(stored);
        Assert.Equal(literalJson, stored.Data);
        Assert.Null(await fixture.Store.GetBlobAsync(UserB, AllowedItem.ToString("D")));

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        const string updatedJson = """{"z":2,"theme":"dark"}""";
        var updated = AssertOk(await fixture.CreateController(UserA).Put(
            AllowedItem.ToString("D"),
            new ClientDataBlobUpdateRequest
            {
                Data = Parse(updatedJson),
                DeviceId = "device-b",
                UpdatedAt = fixture.Clock.UtcNow
            }));

        Assert.Equal(2, updated.Revision);
        Assert.Equal(updatedJson, updated.Data.GetRawText());
        Assert.Equal(fixture.Clock.UtcNow, updated.ServerUpdatedAt);
        Assert.True(updated.ServerUpdatedAt > created.ServerUpdatedAt);
    }

    [Fact]
    public async Task GlobalSettingsBlob_IsAccessibleWithoutLibraryItem()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var globalId = BlobsController.GlobalSettingsItemId.ToString("D");

        Assert.Null(await fixture.Store.GetBlobAsync(UserA, globalId));
        var created = AssertOk(await controller.Put(globalId, NewRequest("""{"settings":{"epubFontScale":120}}""")));
        Assert.Equal(globalId, created.ItemId);
        Assert.Equal(UserA, created.UserId);

        var loaded = AssertOk(await controller.Get(globalId));
        Assert.Equal(created.Revision, loaded.Revision);
        Assert.Equal("""{"settings":{"epubFontScale":120}}""", loaded.Data.GetRawText());

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        var batch = AssertOk(await controller.PutBatch(new ClientDataBlobBatchRequest
        {
            Changes = new[]
            {
                NewEntry(BlobsController.GlobalSettingsItemId, """{"settings":{"epubFontScale":140}}""", fixture.Clock.UtcNow)
            }
        }));
        Assert.Equal(1, batch.Applied);
        Assert.Equal(0, batch.Conflicts);
        Assert.Equal("""{"settings":{"epubFontScale":140}}""", (await fixture.Store.GetBlobAsync(UserA, globalId))!.Data);
        Assert.Null(await fixture.Store.GetBlobAsync(UserB, globalId));
    }

    [Fact]
    public async Task AchievementsAndRatingsBlobs_AreAccessibleWithoutLibraryItem()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        foreach (var reserved in new[]
        {
            BlobsController.AchievementsGlobalItemId,
            BlobsController.RatingsGlobalItemId
        })
        {
            var id = reserved.ToString("D");
            Assert.Null(await fixture.Store.GetBlobAsync(UserA, id));

            var payload = reserved == BlobsController.AchievementsGlobalItemId
                ? """{"schemaVersion":1,"kind":"achievements","achievements":{}}"""
                : """{"schemaVersion":1,"kind":"ratings","ratings":{}}""";
            var created = AssertOk(await controller.Put(id, NewRequest(payload)));
            Assert.Equal(id, created.ItemId);
            Assert.Equal(UserA, created.UserId);

            var loaded = AssertOk(await controller.Get(id));
            Assert.Equal(created.Revision, loaded.Revision);
            Assert.Equal(payload, loaded.Data.GetRawText());

            var batch = AssertOk(await controller.PutBatch(new ClientDataBlobBatchRequest
            {
                Changes = new[]
                {
                    NewEntry(reserved, payload, fixture.Clock.UtcNow.AddSeconds(1))
                }
            }));
            Assert.Equal(1, batch.Applied);
            Assert.Equal(0, batch.Conflicts);
            Assert.Null(await fixture.Store.GetBlobAsync(UserB, id));
        }
    }

    [Fact]
    public async Task Put_Returns409WithCurrentServerBlobWhenUpdatedAtIsStale()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var serverUpdatedAt = fixture.Clock.UtcNow;
        var current = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            new ClientDataBlobUpdateRequest
            {
                Data = Parse("""{"theme":"server"}"""),
                UpdatedAt = serverUpdatedAt
            }));
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        var result = await controller.Put(
            AllowedItem.ToString("D"),
            new ClientDataBlobUpdateRequest
            {
                Data = Parse("""{"theme":"stale"}"""),
                DeviceId = "stale-device",
                UpdatedAt = serverUpdatedAt.AddMinutes(-30)
            });
        var conflict = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        var dto = Assert.IsType<ClientDataBlobDto>(conflict.Value);
        Assert.Equal(current.Revision, dto.Revision);
        Assert.Equal("""{"theme":"server"}""", dto.Data.GetRawText());
        Assert.Equal(serverUpdatedAt, dto.UpdatedAt);
        Assert.Equal(current.ServerUpdatedAt, dto.ServerUpdatedAt);

        var stored = await fixture.Store.GetBlobAsync(UserA, AllowedItem.ToString("D"));
        Assert.Equal("""{"theme":"server"}""", stored!.Data);
        Assert.Equal(1, stored.Revision);

        var equalResult = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            new ClientDataBlobUpdateRequest
            {
                Data = Parse("""{"theme":"equal"}"""),
                UpdatedAt = serverUpdatedAt
            }));
        Assert.Equal(2, equalResult.Revision);
        Assert.Equal("""{"theme":"equal"}""", equalResult.Data.GetRawText());

        fixture.Clock.Advance(TimeSpan.FromSeconds(10));
        var newerResult = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            new ClientDataBlobUpdateRequest
            {
                Data = Parse("""{"theme":"newer"}"""),
                UpdatedAt = fixture.Clock.UtcNow
            }));
        Assert.Equal(3, newerResult.Revision);
    }

    [Fact]
    public async Task Put_WithoutUpdatedAtUsesServerClock()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        var saved = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            new ClientDataBlobUpdateRequest { Data = Parse("{}"), UpdatedAt = null }));

        Assert.Equal(fixture.Clock.UtcNow, saved.UpdatedAt);
        Assert.Equal(fixture.Clock.UtcNow, saved.ServerUpdatedAt);
    }

    [Fact]
    public async Task PutBatch_AppliesValidItemsAndReportsConflictsPerItem()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var serverUpdatedAt = fixture.Clock.UtcNow;

        var existing = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            new ClientDataBlobUpdateRequest
            {
                Data = Parse("""{"version":"server"}"""),
                UpdatedAt = serverUpdatedAt
            }));
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        var batchTime = fixture.Clock.UtcNow;

        var response = AssertOk(await controller.PutBatch(new ClientDataBlobBatchRequest
        {
            Changes = new[]
            {
                NewEntry(AllowedItem, """{"version":"stale"}""", serverUpdatedAt.AddMinutes(-30)),
                NewEntry(AllowedItem2, """{"version":"fresh"}""", batchTime)
            }
        }));

        Assert.Equal(1, response.Applied);
        Assert.Equal(1, response.Conflicts);
        Assert.Equal(2, response.Results.Count);

        var conflict = response.Results[0];
        Assert.Equal(AllowedItem.ToString("D"), conflict.ItemId);
        Assert.True(conflict.Conflict);
        Assert.Equal(existing.Revision, conflict.Blob.Revision);
        Assert.Equal("""{"version":"server"}""", conflict.Blob.Data.GetRawText());
        Assert.Equal(existing.UpdatedAt, conflict.Blob.UpdatedAt);
        Assert.Equal(existing.ServerUpdatedAt, conflict.Blob.ServerUpdatedAt);

        var applied = response.Results[1];
        Assert.Equal(AllowedItem2.ToString("D"), applied.ItemId);
        Assert.False(applied.Conflict);
        Assert.Equal(UserA, applied.Blob.UserId);
        Assert.Equal("""{"version":"fresh"}""", applied.Blob.Data.GetRawText());
        Assert.Equal(batchTime, applied.Blob.UpdatedAt);
        Assert.Equal(batchTime, applied.Blob.ServerUpdatedAt);
        Assert.Equal(1, applied.Blob.Revision);

        Assert.Equal("""{"version":"server"}""", (await fixture.Store.GetBlobAsync(UserA, AllowedItem.ToString("D")))!.Data);
        Assert.Equal("""{"version":"fresh"}""", (await fixture.Store.GetBlobAsync(UserA, AllowedItem2.ToString("D")))!.Data);
        Assert.Null(await fixture.Store.GetBlobAsync(UserB, AllowedItem.ToString("D")));
        Assert.Null(await fixture.Store.GetBlobAsync(UserB, AllowedItem2.ToString("D")));
    }

    [Fact]
    public async Task PutBatch_RejectsMissingAuthenticationAndInvalidPayloads()
    {
        using var fixture = new ControllerFixture();

        var anonymous = fixture.CreateController(null);
        await AssertFailure<UnauthorizedResult, ClientDataBlobBatchResponse>(
            anonymous.PutBatch(new ClientDataBlobBatchRequest()));

        var controller = fixture.CreateController(UserA);
        var nullBody = await AssertFailure<BadRequestObjectResult, ClientDataBlobBatchResponse>(
            controller.PutBatch(null));
        var error = Assert.IsType<ApiErrorResponse>(nullBody.Value);
        Assert.Equal("validation_error", error.Code);

        await AssertFailure<BadRequestObjectResult, ClientDataBlobBatchResponse>(
            controller.PutBatch(new ClientDataBlobBatchRequest { Changes = null! }));
        await AssertFailure<BadRequestObjectResult, ClientDataBlobBatchResponse>(
            controller.PutBatch(new ClientDataBlobBatchRequest
            {
                Changes = new[] { new ClientDataBlobBatchEntry { ItemId = "not-a-guid", Data = Parse("{}") } }
            }));
        await AssertFailure<BadRequestObjectResult, ClientDataBlobBatchResponse>(
            controller.PutBatch(new ClientDataBlobBatchRequest
            {
                Changes = new[] { new ClientDataBlobBatchEntry { ItemId = AllowedItem.ToString("D") } }
            }));
        await AssertFailure<BadRequestObjectResult, ClientDataBlobBatchResponse>(
            controller.PutBatch(new ClientDataBlobBatchRequest
            {
                Changes = new[]
                {
                    NewEntry(AllowedItem, "{}", null),
                    NewEntry(AllowedItem, """{"dup":true}""", null)
                }
            }));

        var tooMany = Enumerable.Range(0, ClientDataBlobValidator.MaxBatchSize + 1)
            .Select(_ => new ClientDataBlobBatchEntry
            {
                ItemId = Guid.NewGuid().ToString("D"),
                Data = Parse("{}")
            })
            .ToArray();
        await AssertFailure<BadRequestObjectResult, ClientDataBlobBatchResponse>(
            controller.PutBatch(new ClientDataBlobBatchRequest { Changes = tooMany }));

        Assert.Null(await fixture.Store.GetBlobAsync(UserA, AllowedItem.ToString("D")));
    }

    [Fact]
    public async Task PutBatch_RejectsForbiddenItemWithoutPartialWrites()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        await AssertFailure<ForbidResult, ClientDataBlobBatchResponse>(
            controller.PutBatch(new ClientDataBlobBatchRequest
            {
                Changes = new[]
                {
                    NewEntry(AllowedItem, """{"allowed":true}""", null),
                    NewEntry(ForbiddenItem, """{"denied":true}""", null)
                }
            }));

        Assert.Null(await fixture.Store.GetBlobAsync(UserA, AllowedItem.ToString("D")));
        Assert.Null(await fixture.Store.GetBlobAsync(UserA, ForbiddenItem.ToString("D")));
    }

    [Fact]
    public async Task PutBatch_EmptyBatchReturnsZeroCounts()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        var response = AssertOk(await controller.PutBatch(new ClientDataBlobBatchRequest()));

        Assert.Equal(0, response.Applied);
        Assert.Equal(0, response.Conflicts);
        Assert.Empty(response.Results);
    }

    [Fact]
    public void BlobDtos_SerializeWithCamelCaseContractAndRawJsonData()
    {
        var dto = new ClientDataBlobDto
        {
            UserId = UserA,
            ItemId = AllowedItem.ToString("D"),
            Data = Parse("""{"theme":"sepia","count":2}"""),
            DeviceId = "device",
            UpdatedAt = DateTime.UtcNow,
            ServerUpdatedAt = DateTime.UtcNow,
            Revision = 4
        };
        var json = JsonSerializer.Serialize(dto, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);
        foreach (var property in new[]
        {
            "userId", "itemId", "data", "deviceId", "updatedAt", "serverUpdatedAt", "revision"
        })
        {
            Assert.True(document.RootElement.TryGetProperty(property, out _), property);
        }

        var data = document.RootElement.GetProperty("data");
        Assert.Equal(JsonValueKind.Object, data.ValueKind);
        Assert.Equal("sepia", data.GetProperty("theme").GetString());
        Assert.Equal(2, data.GetProperty("count").GetInt32());

        var batchResponse = new ClientDataBlobBatchResponse
        {
            Applied = 1,
            Conflicts = 1,
            Results = new[]
            {
                new ClientDataBlobBatchResult
                {
                    ItemId = AllowedItem.ToString("D"),
                    Conflict = false,
                    Blob = dto
                }
            }
        };
        var batchJson = JsonSerializer.Serialize(
            batchResponse,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var batchDocument = JsonDocument.Parse(batchJson);
        Assert.Equal(1, batchDocument.RootElement.GetProperty("applied").GetInt32());
        Assert.Equal(1, batchDocument.RootElement.GetProperty("conflicts").GetInt32());
        var resultElement = batchDocument.RootElement.GetProperty("results")[0];
        Assert.Equal(AllowedItem.ToString("D"), resultElement.GetProperty("itemId").GetString());
        Assert.False(resultElement.GetProperty("conflict").GetBoolean());
        Assert.Equal("sepia", resultElement.GetProperty("blob").GetProperty("data").GetProperty("theme").GetString());

        var batchRequest = JsonSerializer.Deserialize<ClientDataBlobBatchRequest>(
            """
            {
              "changes": [
                {
                  "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
                  "data": {"theme":"night","items":[1,2]},
                  "deviceId": "phone-1",
                  "updatedAt": "2026-12-16T10:00:00Z"
                }
              ]
            }
            """,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(batchRequest);
        var entry = Assert.Single(batchRequest.Changes);
        Assert.Equal(AllowedItem.ToString("D"), entry.ItemId);
        Assert.Equal("night", entry.Data!.Value.GetProperty("theme").GetString());
        Assert.Equal(2, entry.Data.Value.GetProperty("items")[1].GetInt32());
        Assert.Equal("phone-1", entry.DeviceId);
        Assert.Equal(DateTimeKind.Utc, entry.UpdatedAt!.Value.Kind);
    }

    private static MethodInfo GetMethod(string name) =>
        typeof(BlobsController)
            .GetMethods()
            .Single(m => m.Name == name && m.IsPublic);

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static ClientDataBlobUpdateRequest NewRequest(string json) => new()
    {
        Data = Parse(json)
    };

    private static ClientDataBlobBatchEntry NewEntry(
        Guid itemId,
        string json,
        DateTime? updatedAt) => new()
    {
        ItemId = itemId.ToString("D"),
        Data = Parse(json),
        DeviceId = "batch-device",
        UpdatedAt = updatedAt
    };

    private static async Task<TExpected> AssertFailure<TExpected, TValue>(Task<ActionResult<TValue>> action)
    {
        var result = await action;
        return Assert.IsType<TExpected>(result.Result);
    }

    private static T AssertOk<T>(ActionResult<T> result)
    {
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        return Assert.IsType<T>(ok.Value);
    }

    private sealed class ControllerFixture : IDisposable
    {
        private readonly SqliteTestDatabase _database = new();
        private readonly Mock<ILibraryManager> _libraryManager = new();

        public ControllerFixture()
        {
            Clock = new TestClock();
            Store = new SqliteAnnotationStore(_database.DatabasePath, Clock.Now);
            _libraryManager
                .Setup(m => m.GetItemById<BaseItem>(It.IsAny<Guid>(), It.IsAny<Guid>()))
                .Returns((Guid itemId, Guid _) => itemId == AllowedItem || itemId == AllowedItem2
                    ? Mock.Of<BaseItem>()
                    : null);
        }

        public TestClock Clock { get; }

        public SqliteAnnotationStore Store { get; }

        public BlobsController CreateController(Guid? userId)
        {
            var controller = new BlobsController(Store, _libraryManager.Object);
            var claims = userId is null
                ? Array.Empty<Claim>()
                : new[] { new Claim("Jellyfin-UserId", userId.Value.ToString("D")) };
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"))
                }
            };
            return controller;
        }

        public void Dispose()
        {
            _database.Dispose();
        }
    }
}
