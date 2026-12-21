using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.Jellybris.Configuration;
using Jellyfin.Plugin.Jellybris.Controllers;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class AdminControllerTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid AllowedItem = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    [Fact]
    public void AdminController_IsAdminOnlyWithExpectedRoutes()
    {
        var type = typeof(AdminController);
        Assert.NotNull(type.GetCustomAttribute<ApiControllerAttribute>(false));
        var authorize = type.GetCustomAttribute<AuthorizeAttribute>(false);
        Assert.NotNull(authorize);
        Assert.Equal("RequiresElevation", authorize!.Policy);
        var route = type.GetCustomAttribute<RouteAttribute>(false);
        Assert.Equal("Jellybris/Admin", route!.Template);

        Assert.Equal(
            "Status",
            GetMethod(nameof(AdminController.GetStatus)).GetCustomAttribute<HttpGetAttribute>(false)!.Template);
        Assert.Equal(
            "Configuration",
            GetMethod(nameof(AdminController.UpdateConfiguration)).GetCustomAttribute<HttpPutAttribute>(false)!.Template);
        Assert.Equal(
            "Backup",
            GetMethod(nameof(AdminController.Backup)).GetCustomAttribute<HttpGetAttribute>(false)!.Template);
        Assert.Equal(
            "Restore",
            GetMethod(nameof(AdminController.Restore)).GetCustomAttribute<HttpPostAttribute>(false)!.Template);
        var ui = GetMethod(nameof(AdminController.GetUi));
        Assert.Equal("Ui", ui.GetCustomAttribute<HttpGetAttribute>(false)!.Template);
        Assert.NotNull(ui.GetCustomAttribute<AllowAnonymousAttribute>(false));
    }

    [Fact]
    public void Plugin_ExposesEmbeddedConfigurationPage()
    {
        var assembly = typeof(Plugin).Assembly;
        Assert.Contains(typeof(IHasWebPages), typeof(Plugin).GetInterfaces());
        Assert.Contains(Plugin.ConfigurationPageResource, assembly.GetManifestResourceNames());
        Assert.Contains(Plugin.AdminUiResource, assembly.GetManifestResourceNames());

        using var stream = assembly.GetManifestResourceStream(Plugin.ConfigurationPageResource);
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream!);
        var html = reader.ReadToEnd();
        Assert.Contains("jellybrisConfigPage", html);
        Assert.Contains("Jellybris/Admin/Ui?v=0.2.6.2", html);
        Assert.Contains("<iframe", html);

        using var uiStream = assembly.GetManifestResourceStream(Plugin.AdminUiResource);
        Assert.NotNull(uiStream);
        using var uiReader = new StreamReader(uiStream!);
        var uiHtml = uiReader.ReadToEnd();
        Assert.Contains("Jellybris/Admin", uiHtml);
        Assert.Contains("jellybrisConfigPage", uiHtml);
        Assert.Contains("jb-i-trophy", uiHtml);
        Assert.Contains("Logros y valoraciones", uiHtml);
        Assert.Contains("Configuraci\u00f3n persistente", uiHtml);
        Assert.Contains("window.parent.ApiClient", uiHtml);

        // The dashboard iframe loads a complete standalone document; its style,
        // icon sprite and script live inside the page root as well.
        var rootIndex = uiHtml.IndexOf("id=\"jellybrisConfigPage\"", StringComparison.Ordinal);
        var scriptIndex = uiHtml.IndexOf("<script>", StringComparison.Ordinal);
        var lastDivClose = uiHtml.LastIndexOf("</div>", StringComparison.Ordinal);
        Assert.True(rootIndex >= 0);
        Assert.True(uiHtml.IndexOf("<style>", StringComparison.Ordinal) > rootIndex);
        Assert.True(uiHtml.IndexOf("<svg xmlns=\"http://www.w3.org/2000/svg\"", StringComparison.Ordinal) > rootIndex);
        Assert.True(scriptIndex > rootIndex);
        Assert.True(lastDivClose > scriptIndex);

        var temp = Path.Combine(Path.GetTempPath(), "jellybris-plugin-page-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var paths = new Mock<IApplicationPaths>();
            paths.SetupGet(p => p.PluginConfigurationsPath).Returns(temp);
            paths.SetupGet(p => p.PluginsPath).Returns(temp);
            paths.SetupGet(p => p.DataPath).Returns(temp);
            paths.SetupGet(p => p.ProgramDataPath).Returns(temp);
            paths.SetupGet(p => p.ConfigurationDirectoryPath).Returns(temp);
            paths.SetupGet(p => p.CachePath).Returns(temp);
            paths.SetupGet(p => p.TempDirectory).Returns(temp);
            var plugin = new Plugin(paths.Object, new Mock<IXmlSerializer>().Object);
            var page = Assert.Single(plugin.GetPages());
            Assert.Equal("JellybrisAdmin", page.Name);
            Assert.Equal("Jellybris", page.DisplayName);
            Assert.Equal(Plugin.ConfigurationPageResource, page.EmbeddedResourcePath);
            Assert.False(page.EnableInMainMenu);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Fact]
    public void AdminUi_ReturnsStandaloneDocumentWithNoCacheHeaders()
    {
        using var fixture = new AdminFixture();
        var controller = fixture.CreateAdminController();
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };

        var result = Assert.IsType<ContentResult>(controller.GetUi());

        Assert.Equal("text/html; charset=utf-8", result.ContentType);
        Assert.Contains("jellybrisConfigPage", result.Content);
        Assert.Contains("window.parent.ApiClient", result.Content);
        Assert.Contains("no-store", controller.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public void Configuration_ClampsLimitsAndProvidesEffectiveValues()
    {
        var defaults = new PluginConfiguration();
        Assert.True(defaults.AnnotationsEnabled);
        Assert.True(defaults.ReadingProgressEnabled);
        Assert.True(defaults.ClientDataBlobsEnabled);
        Assert.True(defaults.ReadingSessionsEnabled);
        Assert.True(defaults.StatisticsEnabled);
        Assert.Equal(500, defaults.GetEffectiveMaxAnnotationChangesPerSync());
        Assert.Equal(100, defaults.GetEffectiveMaxProgressBatchSize());
        Assert.Equal(100, defaults.GetEffectiveMaxBlobBatchSize());
        Assert.Equal(64 * 1024, defaults.GetEffectiveMaxBlobBytes());

        var clamped = new PluginConfiguration
        {
            MaxAnnotationChangesPerSync = 9999,
            MaxProgressBatchSize = 0,
            MaxBlobBatchSize = -1,
            MaxBlobBytes = 10
        };
        Assert.Equal(PluginConfiguration.MaxConfiguredBatchSize, clamped.GetEffectiveMaxAnnotationChangesPerSync());
        Assert.Equal(100, clamped.GetEffectiveMaxProgressBatchSize());
        Assert.Equal(100, clamped.GetEffectiveMaxBlobBatchSize());
        Assert.Equal(PluginConfiguration.MinConfiguredBlobBytes, clamped.GetEffectiveMaxBlobBytes());
        clamped.MaxBlobBytes = 9_999_999;
        Assert.Equal(PluginConfiguration.MaxConfiguredBlobBytes, clamped.GetEffectiveMaxBlobBytes());
    }

    [Fact]
    public async Task Status_ReturnsPluginMetadataConfigurationLimitsAndDatabaseDiagnostics()
    {
        using var fixture = new AdminFixture();
        await fixture.Store.UpsertAsync(NewAnnotation(Guid.NewGuid().ToString("D")));
        await fixture.Store.StartSessionAsync(UserA, AllowedItem.ToString("D"), "device-a");
        var controller = fixture.CreateAdminController();

        var status = AssertOk(await controller.GetStatus());

        Assert.Equal("Jellybris", status.PluginName);
        Assert.Equal(Guid.Parse("e3c8cfac-dbf7-450c-a4e4-224c8911a638").ToString("D"), status.PluginId);
        Assert.Equal(Plugin.PluginVersion.ToString(4), status.PluginVersion);
        Assert.Equal("Active", status.Status);
        Assert.True(status.AbiCompatible);
        Assert.Equal("12.0.0.0", status.TargetAbi);
        Assert.Equal("12.0.0.0", status.MinServerVersion);
        Assert.Equal("12.99.99.99", status.MaxServerVersion);
        Assert.Equal("12.4.0.0", status.TestedServerVersion);
        Assert.False(string.IsNullOrWhiteSpace(status.RuntimeVersion));
        Assert.Contains("Jellyfin", status.CompatibilityNote);
        Assert.True(status.Configuration.AnnotationsEnabled);
        Assert.True(status.Configuration.ReadingProgressEnabled);
        Assert.True(status.Configuration.ClientDataBlobsEnabled);
        Assert.True(status.Configuration.ReadingSessionsEnabled);
        Assert.True(status.Configuration.StatisticsEnabled);
        Assert.Equal(30, status.Configuration.InactiveSessionTimeoutMinutes);
        Assert.Equal(30, status.EffectiveInactiveSessionTimeoutMinutes);
        Assert.Equal(500, status.Limits.MaxAnnotationChangesPerSync);
        Assert.Equal(100, status.Limits.MaxProgressBatchSize);
        Assert.Equal(100, status.Limits.MaxBlobBatchSize);
        Assert.Equal(65_536, status.Limits.MaxBlobBytes);
        Assert.Equal(10_000, status.Limits.MaxNoteLength);
        Assert.Equal(SqliteAnnotationStore.CurrentSchemaVersion, status.Database.SchemaVersion);
        Assert.Equal(SqliteAnnotationStore.CurrentSchemaVersion, status.Database.CurrentSchemaVersion);
        Assert.True(status.Database.IntegrityOk);
        Assert.Equal(1, status.Database.AnnotationsCount);
        Assert.Equal(1, status.Database.ReadingSessionsCount);
        Assert.Equal(1, status.Database.ActiveReadingSessionsCount);
        Assert.True(status.Database.DatabaseSizeBytes > 0);
        Assert.Equal(
            status.Database.DatabaseSizeBytes + status.Database.WalSizeBytes + status.Database.ShmSizeBytes,
            status.Database.TotalSizeBytes);
    }

    [Fact]
    public async Task UpdateConfiguration_PersistsPartialChangesAndRejectsInvalidValues()
    {
        using var fixture = new AdminFixture();
        var controller = fixture.CreateAdminController();

        var nullBody = await controller.UpdateConfiguration(null);
        AssertValidationError(nullBody, "Request body is required.");

        var updated = AssertOk(await controller.UpdateConfiguration(new AdminConfigurationUpdateRequest
        {
            AnnotationsEnabled = false,
            ClientDataBlobsEnabled = false,
            InactiveSessionTimeoutMinutes = 45,
            MaxAnnotationChangesPerSync = 321,
            MaxProgressBatchSize = 75,
            MaxBlobBatchSize = 60,
            MaxBlobBytes = 4096
        }));

        Assert.False(updated.Configuration.AnnotationsEnabled);
        Assert.False(updated.Configuration.ClientDataBlobsEnabled);
        Assert.True(updated.Configuration.ReadingProgressEnabled);
        Assert.True(updated.Configuration.ReadingSessionsEnabled);
        Assert.True(updated.Configuration.StatisticsEnabled);
        Assert.Equal(45, updated.Configuration.InactiveSessionTimeoutMinutes);
        Assert.Equal(45, updated.EffectiveInactiveSessionTimeoutMinutes);
        Assert.Equal(321, updated.Configuration.MaxAnnotationChangesPerSync);
        Assert.Equal(75, updated.Configuration.MaxProgressBatchSize);
        Assert.Equal(60, updated.Configuration.MaxBlobBatchSize);
        Assert.Equal(4096, updated.Configuration.MaxBlobBytes);
        Assert.Equal(45, fixture.Configuration.InactiveSessionTimeoutMinutes);

        // Partial update: omitted fields keep current values.
        var partial = AssertOk(await controller.UpdateConfiguration(new AdminConfigurationUpdateRequest
        {
            StatisticsEnabled = false,
            InactiveSessionTimeoutMinutes = 90
        }));
        Assert.False(partial.Configuration.AnnotationsEnabled);
        Assert.False(partial.Configuration.StatisticsEnabled);
        Assert.Equal(90, partial.Configuration.InactiveSessionTimeoutMinutes);
        Assert.Equal(321, partial.Configuration.MaxAnnotationChangesPerSync);
        Assert.Equal(4096, partial.Configuration.MaxBlobBytes);

        var invalidRequests = new[]
        {
            new AdminConfigurationUpdateRequest { InactiveSessionTimeoutMinutes = 0 },
            new AdminConfigurationUpdateRequest { InactiveSessionTimeoutMinutes = PluginConfiguration.MaxInactiveSessionTimeoutMinutes + 1 },
            new AdminConfigurationUpdateRequest { MaxAnnotationChangesPerSync = 0 },
            new AdminConfigurationUpdateRequest { MaxAnnotationChangesPerSync = PluginConfiguration.MaxConfiguredBatchSize + 1 },
            new AdminConfigurationUpdateRequest { MaxProgressBatchSize = 0 },
            new AdminConfigurationUpdateRequest { MaxBlobBatchSize = 0 },
            new AdminConfigurationUpdateRequest { MaxBlobBytes = PluginConfiguration.MinConfiguredBlobBytes - 1 },
            new AdminConfigurationUpdateRequest { MaxBlobBytes = PluginConfiguration.MaxConfiguredBlobBytes + 1 }
        };
        foreach (var request in invalidRequests)
        {
            var response = await controller.UpdateConfiguration(request);
            AssertValidationError(response, null);
        }

        Assert.Equal(90, fixture.Configuration.InactiveSessionTimeoutMinutes);
        Assert.False(fixture.Configuration.StatisticsEnabled);
    }

    [Fact]
    public async Task UpdateConfiguration_Returns500WhenPersistenceFails()
    {
        using var fixture = new AdminFixture(saver: _ => throw new InvalidOperationException("disk full"));
        var controller = fixture.CreateAdminController();

        var result = await controller.UpdateConfiguration(new AdminConfigurationUpdateRequest
        {
            InactiveSessionTimeoutMinutes = 20
        });

        var error = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status500InternalServerError, error.StatusCode);
        var apiError = Assert.IsType<ApiErrorResponse>(error.Value);
        Assert.Equal("configuration_save_failed", apiError.Code);
        Assert.Contains("disk full", apiError.Message);
    }

    [Fact]
    public async Task BackupAndRestore_RoundTripsDatabaseAndValidatesPayloads()
    {
        using var fixture = new AdminFixture();
        var firstId = Guid.NewGuid().ToString("D");
        await fixture.Store.UpsertAsync(NewAnnotation(firstId, "backup note"));
        var controller = fixture.CreateAdminController();

        var backup = AssertOk(await controller.Backup());
        var bytes = Convert.FromBase64String(backup.ContentBase64);
        var expectedSha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        Assert.Equal(expectedSha, backup.Sha256);
        Assert.Equal(bytes.Length, backup.SizeBytes);
        Assert.Equal(Plugin.PluginVersion.ToString(4), backup.PluginVersion);
        Assert.Equal(SqliteAnnotationStore.CurrentSchemaVersion, backup.SchemaVersion);
        Assert.EndsWith(".db", backup.FileName);
        Assert.Equal("SQLite format 3", Encoding.ASCII.GetString(bytes, 0, 15));

        var secondId = Guid.NewGuid().ToString("D");
        await fixture.Store.UpsertAsync(NewAnnotation(secondId, "added after backup"));
        var beforeRestore = AssertOk(await controller.GetStatus());
        Assert.Equal(2, beforeRestore.Database.AnnotationsCount);

        var restored = AssertOk(await controller.Restore(new AdminRestoreRequest
        {
            ContentBase64 = backup.ContentBase64,
            Sha256 = backup.Sha256
        }));
        Assert.True(restored.Restored);
        Assert.Equal(backup.Sha256, restored.Sha256);
        Assert.Equal(bytes.Length, restored.SizeBytes);
        Assert.Equal(1, restored.Database.AnnotationsCount);
        Assert.True(restored.Database.IntegrityOk);
        Assert.Equal(SqliteAnnotationStore.CurrentSchemaVersion, restored.Database.SchemaVersion);
        Assert.NotNull(await fixture.Store.GetByIdAsync(UserA, firstId));
        Assert.Null(await fixture.Store.GetByIdAsync(UserA, secondId));

        AssertValidationError(
            await controller.Restore(null),
            "contentBase64 is required.");
        AssertValidationError(
            await controller.Restore(new AdminRestoreRequest { ContentBase64 = "not-base64!!" }),
            "valid base64");
        AssertValidationError(
            await controller.Restore(new AdminRestoreRequest
            {
                ContentBase64 = backup.ContentBase64,
                Sha256 = new string('0', 64)
            }),
            "sha256_mismatch");
        AssertValidationError(
            await controller.Restore(new AdminRestoreRequest
            {
                ContentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("not a sqlite database"))
            }),
            "Backup invalido");

        // A SQLite file with a newer schema version is rejected before writing.
        var newerPath = Path.Combine(fixture.Database.DirectoryPath, "newer.db");
        await using (var connection = new SqliteConnection($"Data Source={newerPath};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 999;";
            await command.ExecuteNonQueryAsync();
        }

        var newerBytes = await File.ReadAllBytesAsync(newerPath);
        AssertValidationError(
            await controller.Restore(new AdminRestoreRequest
            {
                ContentBase64 = Convert.ToBase64String(newerBytes)
            }),
            "newer than supported");
        Assert.Equal(1, (await fixture.Store.GetDatabaseDiagnosticsAsync()).AnnotationsCount);
    }

    [Fact]
    public async Task DisabledModules_Return503WithActionableErrorAcrossControllers()
    {
        using var fixture = new AdminFixture(configuration: new PluginConfiguration
        {
            AnnotationsEnabled = false,
            ReadingProgressEnabled = false,
            ClientDataBlobsEnabled = false,
            ReadingSessionsEnabled = false,
            StatisticsEnabled = false
        });
        var library = CreateLibraryManager();
        var configStore = fixture.ConfigurationStore;
        var itemId = AllowedItem.ToString("D");

        var annotations = WithUser(new AnnotationsController(
            fixture.Store,
            library,
            NullLogger<AnnotationsController>.Instance,
            configStore), UserA);
        var annotationResult = await annotations.List(itemId);
        AssertModuleDisabled(annotationResult.Result);

        var progress = WithUser(new ProgressController(fixture.Store, library, configStore), UserA);
        var progressResult = await progress.Get(itemId);
        AssertModuleDisabled(progressResult.Result);

        var blobs = WithUser(new BlobsController(fixture.Store, library, configStore), UserA);
        var blobResult = await blobs.Get(itemId);
        AssertModuleDisabled(blobResult.Result);

        var sessions = WithUser(new SessionsController(fixture.Store, library, configStore), UserA);
        var sessionResult = await sessions.Start(new StartReadingSessionRequest { ItemId = itemId });
        AssertModuleDisabled(sessionResult.Result);

        var statistics = WithUser(new StatisticsController(
            new ReadingStatisticsService(fixture.Store, fixture.Store),
            configStore), UserA);
        var statsResult = await statistics.Get();
        AssertModuleDisabled(statsResult.Result);

        Assert.Null(await fixture.Store.GetByIdAsync(
            UserA,
            Guid.NewGuid().ToString("D")));
    }

    [Fact]
    public async Task ConfiguredLimits_AreEnforcedByControllers()
    {
        using var fixture = new AdminFixture(configuration: new PluginConfiguration
        {
            MaxAnnotationChangesPerSync = 2,
            MaxProgressBatchSize = 2,
            MaxBlobBatchSize = 2,
            MaxBlobBytes = 1024
        });
        var library = CreateLibraryManager();
        var configStore = fixture.ConfigurationStore;
        var itemId = AllowedItem.ToString("D");

        var annotations = WithUser(new AnnotationsController(
            fixture.Store,
            library,
            NullLogger<AnnotationsController>.Instance,
            configStore), UserA);
        var annotationResponse = await annotations.Sync(new SyncRequest
        {
            Changes = Enumerable.Range(0, 3)
                .Select(_ => new AnnotationUpsertRequest
                {
                    Id = Guid.NewGuid().ToString("D"),
                    ItemId = itemId,
                    Kind = AnnotationKind.Highlight,
                    Format = "epub",
                    Color = 0xFFFFEB3B
                })
                .ToArray()
        });
        AssertValidationError(annotationResponse, "at most 2");

        var progress = WithUser(new ProgressController(fixture.Store, library, configStore), UserA);
        var progressResponse = await progress.PutBatch(new ReadingProgressBatchRequest
        {
            Changes = Enumerable.Range(0, 3)
                .Select(_ => new ReadingProgressBatchEntry
                {
                    ItemId = Guid.NewGuid().ToString("D"),
                    Percentage = 10
                })
                .ToArray()
        });
        AssertValidationError(progressResponse, "at most 2");

        var blobs = WithUser(new BlobsController(fixture.Store, library, configStore), UserA);
        var blobBatchResponse = await blobs.PutBatch(new ClientDataBlobBatchRequest
        {
            Changes = Enumerable.Range(0, 3)
                .Select(_ => new ClientDataBlobBatchEntry
                {
                    ItemId = Guid.NewGuid().ToString("D"),
                    Data = Parse("{}")
                })
                .ToArray()
        });
        AssertValidationError(blobBatchResponse, "at most 2");

        var bigBlob = Parse(JsonSerializer.Serialize(new { text = new string('x', 2000) }));
        var blobResponse = await blobs.Put(
            itemId,
            new ClientDataBlobUpdateRequest { Data = bigBlob });
        AssertValidationError(blobResponse, "1024");
    }

    private static AnnotationRecord NewAnnotation(string id, string note = "note") =>
        new()
        {
            Id = id,
            UserId = UserA,
            ItemId = AllowedItem.ToString("D"),
            Kind = AnnotationKind.Note,
            Format = "epub",
            Note = note,
            SelectedText = "text",
            Color = 0xFFFFEB3B,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static ILibraryManager CreateLibraryManager()
    {
        var library = new Mock<ILibraryManager>();
        library
            .Setup(m => m.GetItemById<BaseItem>(It.IsAny<Guid>(), It.IsAny<Guid>()))
            .Returns(Mock.Of<BaseItem>());
        return library.Object;
    }

    private static T WithUser<T>(T controller, Guid userId)
        where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    new[] { new Claim("Jellyfin-UserId", userId.ToString("D")) },
                    "Test"))
            }
        };
        return controller;
    }

    private static MethodInfo GetMethod(string name) =>
        typeof(AdminController)
            .GetMethods()
            .Single(m => m.Name == name && m.IsPublic);

    private static T AssertOk<T>(ActionResult<T> result)
    {
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        return Assert.IsType<T>(ok.Value);
    }

    private static void AssertValidationError<T>(ActionResult<T> result, string? expectedFragment)
    {
        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        var error = Assert.IsType<ApiErrorResponse>(badRequest.Value);
        Assert.Equal("validation_error", error.Code);
        if (expectedFragment is not null)
        {
            Assert.Contains(expectedFragment, error.Message);
        }
    }

    private static void AssertModuleDisabled(ActionResult? result)
    {
        var status = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, status.StatusCode);
        var error = Assert.IsType<ApiErrorResponse>(status.Value);
        Assert.Equal("module_disabled", error.Code);
        Assert.Contains("disabled", error.Message);
    }

    private sealed class AdminFixture : IDisposable
    {
        private readonly SqliteTestDatabase _database = new();

        public AdminFixture(
            PluginConfiguration? configuration = null,
            Action<PluginConfiguration>? saver = null)
        {
            Configuration = configuration ?? new PluginConfiguration();
            Database = _database;
            Store = new SqliteAnnotationStore(_database.DatabasePath);
            ConfigurationStore = new PluginConfigurationStore(
                () => Configuration,
                saved =>
                {
                    if (saver is not null)
                    {
                        saver(saved);
                    }

                    Configuration = saved;
                });
        }

        public PluginConfiguration Configuration { get; private set; }

        public SqliteTestDatabase Database { get; }

        public SqliteAnnotationStore Store { get; }

        public PluginConfigurationStore ConfigurationStore { get; }

        public AdminController CreateAdminController() =>
            new(Store, ConfigurationStore, new PluginInfoService());

        public void Dispose()
        {
            _database.Dispose();
        }
    }
}
