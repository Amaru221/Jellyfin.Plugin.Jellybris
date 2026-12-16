using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Validation;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class ReadingSessionValidatorTests
{
    private static readonly Guid ItemId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    [Fact]
    public void ValidateStart_AcceptsValidPayloads()
    {
        Assert.Null(ReadingSessionValidator.ValidateStart(new StartReadingSessionRequest
        {
            ItemId = ItemId.ToString("D")
        }));
        Assert.Null(ReadingSessionValidator.ValidateStart(new StartReadingSessionRequest
        {
            ItemId = $" {ItemId.ToString("D").ToUpperInvariant()} ",
            DeviceId = null
        }));
        Assert.Null(ReadingSessionValidator.ValidateStart(new StartReadingSessionRequest
        {
            ItemId = ItemId.ToString("D"),
            DeviceId = new string('d', ReadingSessionValidator.MaxDeviceIdLength)
        }));
    }

    [Fact]
    public void ValidateStart_RejectsNullAndInvalidItemId()
    {
        Assert.NotNull(ReadingSessionValidator.ValidateStart(null));
        Assert.NotNull(ReadingSessionValidator.ValidateStart(new StartReadingSessionRequest()));
        Assert.NotNull(ReadingSessionValidator.ValidateStart(new StartReadingSessionRequest
        {
            ItemId = "not-a-guid"
        }));
        Assert.NotNull(ReadingSessionValidator.ValidateStart(new StartReadingSessionRequest
        {
            ItemId = Guid.Empty.ToString("D")
        }));
    }

    [Fact]
    public void ValidateStart_RejectsInvalidDeviceId()
    {
        Assert.NotNull(ReadingSessionValidator.ValidateStart(new StartReadingSessionRequest
        {
            ItemId = ItemId.ToString("D"),
            DeviceId = new string('d', ReadingSessionValidator.MaxDeviceIdLength + 1)
        }));
        Assert.NotNull(ReadingSessionValidator.ValidateStart(new StartReadingSessionRequest
        {
            ItemId = ItemId.ToString("D"),
            DeviceId = "bad\u0001device"
        }));
    }
}
