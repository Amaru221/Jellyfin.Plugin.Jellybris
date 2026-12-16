using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Validation;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class AnnotationValidatorTests
{
    private const string ValidId = "11111111-1111-1111-1111-111111111111";
    private const string ValidItemId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";

    [Fact]
    public void ValidateUpsertRequest_AcceptsValidPayloadAtBoundaries()
    {
        var request = ValidRequest() with
        {
            Format = new string('a', AnnotationValidator.MaxFormatLength),
            Page = AnnotationValidator.MaxPage,
            CfiStart = new string('c', AnnotationValidator.MaxCfiLength),
            CfiEnd = new string('d', AnnotationValidator.MaxCfiLength),
            SelectedText = "line1\nline2\tTabbed\r\n" + new string('s', AnnotationValidator.MaxSelectedTextLength - 23),
            Note = "line1\nline2\tTabbed\r\n" + new string('n', AnnotationValidator.MaxNoteLength - 23),
            Rects = Enumerable.Repeat(0.5, AnnotationValidator.MaxRectValues).ToArray()
        };

        Assert.Null(AnnotationValidator.ValidateUpsertRequest(request));
    }

    [Fact]
    public void ValidateUpsertRequest_RejectsMissingBodyAndInvalidIdentity()
    {
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(null));
        Assert.Contains("id", AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Id = "" }), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("id", AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Id = "not-a-guid" }), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("id", AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Id = Guid.Empty.ToString("D") }), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("itemId", AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { ItemId = "invalid" }), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("itemId", AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { ItemId = Guid.Empty.ToString("D") }), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateUpsertRequest_RejectsFormatKindAndPageErrors()
    {
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Format = "" }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Format = new string('a', AnnotationValidator.MaxFormatLength + 1) }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Format = "epub format" }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Format = "epub/" }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Kind = (AnnotationKind)99 }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Page = -1 }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Page = AnnotationValidator.MaxPage + 1 }));
    }

    [Fact]
    public void ValidateUpsertRequest_RejectsOversizedTextFields()
    {
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(
            ValidRequest() with { Note = new string('n', AnnotationValidator.MaxNoteLength + 1) }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(
            ValidRequest() with { SelectedText = new string('s', AnnotationValidator.MaxSelectedTextLength + 1) }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(
            ValidRequest() with { CfiStart = new string('c', AnnotationValidator.MaxCfiLength + 1) }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(
            ValidRequest() with { CfiEnd = new string('c', AnnotationValidator.MaxCfiLength + 1) }));
    }

    [Fact]
    public void ValidateUpsertRequest_RejectsDisallowedControlCharacters()
    {
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Note = "bad\0note" }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { SelectedText = "bad\u0001text" }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { CfiStart = "epub\ncfi" }));
        Assert.Null(AnnotationValidator.ValidateUpsertRequest(ValidRequest() with { Note = "line1\nline2\tok" }));
    }

    [Fact]
    public void ValidateUpsertRequest_RejectsInvalidRects()
    {
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(
            ValidRequest() with { Rects = new[] { 0.1, 0.2, 0.3 } }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(
            ValidRequest() with { Rects = Enumerable.Repeat(0.5, AnnotationValidator.MaxRectValues + 4).ToArray() }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(
            ValidRequest() with { Rects = new[] { 0.1, double.NaN, 0.3, 0.4 } }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(
            ValidRequest() with { Rects = new[] { 0.1, double.PositiveInfinity, 0.3, 0.4 } }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(
            ValidRequest() with { Rects = new[] { -0.01, 0.2, 0.3, 0.4 } }));
        Assert.NotNull(AnnotationValidator.ValidateUpsertRequest(
            ValidRequest() with { Rects = new[] { 0.1, 0.2, 1.01, 0.4 } }));
        Assert.Null(AnnotationValidator.ValidateUpsertRequest(
            ValidRequest() with { Rects = new[] { 0d, 0d, 1d, 1d } }));
    }

    [Fact]
    public void ValidateSyncRequest_ValidatesBatchShapeAndItems()
    {
        Assert.NotNull(AnnotationValidator.ValidateSyncRequest(null));
        Assert.NotNull(AnnotationValidator.ValidateSyncRequest(new SyncRequest { Changes = null! }));
        Assert.NotNull(AnnotationValidator.ValidateSyncRequest(new SyncRequest { ItemId = "bad" }));

        var tooMany = Enumerable.Range(0, AnnotationValidator.MaxChangesPerSync + 1)
            .Select(_ => ValidRequest())
            .ToArray();
        Assert.NotNull(AnnotationValidator.ValidateSyncRequest(new SyncRequest { Changes = tooMany }));

        var invalidChange = AnnotationValidator.ValidateSyncRequest(new SyncRequest
        {
            Changes = new[] { ValidRequest(), ValidRequest() with { Page = -1 } }
        });
        Assert.NotNull(invalidChange);
        Assert.StartsWith("changes[1]:", invalidChange, StringComparison.Ordinal);

        Assert.Null(AnnotationValidator.ValidateSyncRequest(new SyncRequest
        {
            ItemId = ValidItemId,
            Changes = new[] { ValidRequest() }
        }));
    }

    [Fact]
    public void GuidHelpers_ValidateAndNormalize()
    {
        Assert.True(AnnotationValidator.IsValidGuid("  AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA  "));
        Assert.False(AnnotationValidator.IsValidGuid(Guid.Empty.ToString("D")));
        Assert.False(AnnotationValidator.IsValidGuid("not-a-guid"));
        Assert.Equal(
            "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
            AnnotationValidator.NormalizeGuid("AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA"));
    }

    private static AnnotationUpsertRequest ValidRequest() => new()
    {
        Id = ValidId,
        ItemId = ValidItemId,
        Kind = AnnotationKind.Highlight,
        Format = "epub",
        CfiStart = "epubcfi(/6/4!/4/2/1:0)",
        CfiEnd = "epubcfi(/6/4!/4/2/1:12)",
        Page = 1,
        Rects = new[] { 0.1, 0.2, 0.8, 0.3 },
        SelectedText = "selected",
        Note = "note",
        Color = 0xFFFFEB3BL
    };
}
