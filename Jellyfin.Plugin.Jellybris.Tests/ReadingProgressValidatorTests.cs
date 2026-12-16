using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Validation;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class ReadingProgressValidatorTests
{
    [Fact]
    public void Validate_AcceptsMinimalAndFullPayloads()
    {
        Assert.Null(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest()));
        Assert.Null(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            Percentage = 100,
            Position = " epubcfi(/6/4!/4/2/1:0) ",
            IsFinished = true,
            CurrentPage = 500,
            TotalPages = 500,
            ChapterIndex = 12,
            ChapterTitle = "Chapter\nTitle",
            PageInChapter = 8,
            TotalPagesInChapter = 10,
            DeviceId = "phone-1",
            LastReadAt = DateTime.UtcNow
        }));
    }

    [Fact]
    public void Validate_RejectsNullInvalidAndOutOfRangePercentage()
    {
        Assert.NotNull(ReadingProgressValidator.Validate(null));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest { Percentage = -0.1 }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest { Percentage = 100.1 }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest { Percentage = double.NaN }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest { Percentage = double.PositiveInfinity }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest { Percentage = double.NegativeInfinity }));
    }

    [Fact]
    public void Validate_RejectsInvalidPosition()
    {
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            Position = new string('x', ReadingProgressValidator.MaxPositionLength + 1)
        }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            Position = "cfi\u0001bad"
        }));
    }

    [Fact]
    public void Validate_RejectsInvalidPagePairs()
    {
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest { CurrentPage = -1 }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest { TotalPages = -1 }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            CurrentPage = ReadingProgressValidator.MaxCounter + 1
        }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            CurrentPage = 11,
            TotalPages = 10
        }));
        Assert.Null(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            CurrentPage = 11,
            TotalPages = 0
        }));

        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            PageInChapter = -1
        }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            TotalPagesInChapter = ReadingProgressValidator.MaxCounter + 1
        }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            PageInChapter = 5,
            TotalPagesInChapter = 4
        }));
    }

    [Fact]
    public void Validate_RejectsInvalidChapterFields()
    {
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest { ChapterIndex = -1 }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            ChapterIndex = ReadingProgressValidator.MaxCounter + 1
        }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            ChapterTitle = new string('t', ReadingProgressValidator.MaxChapterTitleLength + 1)
        }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            ChapterTitle = "bad\u0000title"
        }));
    }

    [Fact]
    public void Validate_RejectsInvalidDeviceIdAndLastReadAt()
    {
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            DeviceId = new string('d', ReadingProgressValidator.MaxDeviceIdLength + 1)
        }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            DeviceId = "bad\u0007device"
        }));
        Assert.NotNull(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            LastReadAt = default(DateTime)
        }));
        Assert.Null(ReadingProgressValidator.Validate(new ReadingProgressUpdateRequest
        {
            LastReadAt = null
        }));
    }
}
