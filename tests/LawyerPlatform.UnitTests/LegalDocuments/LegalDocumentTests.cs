using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.AdminLegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Infrastructure.LegalDocuments;

namespace LawyerPlatform.UnitTests.LegalDocuments;

public sealed class LegalDocumentTests
{
    private static readonly Guid Actor = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
    private static readonly LegalDocumentText Complete = new(" عنوان ", " Title ", "<p>النص</p>", "<p>Text</p>", "Revision");

    [Fact]
    public void FixedDocumentsHaveStableIdentitiesAndOnlyRefundIsOptional()
    {
        Assert.Equal(4, LegalDocumentDefinition.All.Count);
        Assert.Equal(4, LegalDocumentDefinition.All.Select(item => item.Id).Distinct().Count());
        foreach (var definition in LegalDocumentDefinition.All)
        {
            var root = LegalDocument.CreateFixed(definition.Type, Now).Value;
            Assert.Equal(definition.Id, root.Id);
            Assert.Equal(0, root.LastVersionNumber);
            Assert.Equal(0L, root.Revision);
            Assert.Null(root.CurrentPublishedVersionId);
            Assert.Equal(definition.Type != LegalDocumentType.RefundPolicy, definition.IsEssential);
        }
        Expect(LegalDocument.CreateFixed((LegalDocumentType)5, Now), "InvalidType");
    }

    [Fact]
    public void DeletedFirstDraftDoesNotConsumeTheOnlySummaryExemption()
    {
        var root = Refund();
        var first = Draft(root);
        Assert.Equal(LegalDocumentText.Empty, first.GetText());
        Expect(root.CreateDraft(true, null, Complete, Actor, Now), "DraftAlreadyExists");
        Assert.True(root.DeleteDraft(first, Actor, Now).IsSuccess);
        Assert.Equal(Actor, first.DeletedByUserId);
        Assert.True(first.IsDeleted);
        Expect(root.EditDraft(first, Complete, Actor, Now), "EditNotAllowed");

        var second = Draft(root);
        Assert.Equal(2, second.VersionNumber);
        Assert.Null(second.SourceVersionId);
        Assert.Equal(LegalDocumentText.Empty, second.GetText());
        Expect(root.Publish(second, null, Complete with { ChangeSummary = " " }, true, Actor, Now), "ChangeSummaryRequired");
        Assert.Null(root.CurrentPublishedVersionId);
        Assert.Equal(3, root.Revision);
    }

    [Fact]
    public void ReplacementRetainsImmutableBilingualHistoryAndCreatesNewEffectiveInterval()
    {
        var root = Refund();
        var first = Draft(root);
        Assert.True(root.Publish(first, null, Complete, true, Actor, Now).IsSuccess);
        var oldText = first.GetText();
        var copyActor = Guid.NewGuid();
        var later = Now.AddMinutes(1);
        var second = root.CreateDraft(false, first, oldText, copyActor, later).Value;

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(first.Id, second.SourceVersionId);
        Assert.Equal(oldText with { ChangeSummary = "" }, second.GetText());
        Assert.Equal(copyActor, second.CreatedByUserId);
        Assert.Equal(later, second.CreatedOnUtc);
        Assert.Null(second.PublishedOnUtc);
        Assert.Null(second.PublishedByUserId);
        Assert.Null(second.EffectiveToUtc);
        Assert.Null(second.ModifiedOnUtc);

        Assert.True(root.Publish(second, first, Complete with { TitleEn = "Changed" }, true, copyActor, later).IsSuccess);
        Assert.Equal(first.EffectiveToUtc, second.EffectiveFromUtc);
        Assert.Equal(later, second.PublishedOnUtc);
        Assert.Equal(second.Id, root.CurrentPublishedVersionId);
        Assert.Equal(oldText, first.GetText());
        Assert.Equal(LegalDocumentVersionStatus.Archived, first.GetStatus(root.CurrentPublishedVersionId));
        Assert.Equal(LegalDocumentVersionStatus.Published, second.GetStatus(root.CurrentPublishedVersionId));
        Expect(root.EditDraft(first, Complete, Actor, later), "EditNotAllowed");
        Expect(root.DeleteDraft(second, Actor, later), "DeleteNotAllowed");
        Expect(root.Publish(second, second, Complete, true, Actor, later), "PublishNotAllowed");
    }

    [Theory]
    [InlineData(LegalDocumentType.TermsAndConditions)]
    [InlineData(LegalDocumentType.PrivacyPolicy)]
    [InlineData(LegalDocumentType.LawyerAgreement)]
    public void EssentialDocumentsCannotBeDeactivated(LegalDocumentType type)
    {
        var root = LegalDocument.CreateFixed(type, Now).Value;
        var version = Draft(root);
        Assert.True(root.Publish(version, null, Complete, true, Actor, Now).IsSuccess);
        Expect(root.Deactivate(version, "Reason", Actor, Now), "DeactivationNotAllowed");
        Assert.Equal(version.Id, root.CurrentPublishedVersionId);
        Assert.Null(version.EffectiveToUtc);
    }

    [Fact]
    public void RefundDeactivationPreservesDraftAndCanOnlyBeReplacedWithANewId()
    {
        var root = Refund();
        var published = Draft(root);
        Assert.True(root.Publish(published, null, Complete, true, Actor, Now).IsSuccess);
        var draft = Draft(root);
        Expect(root.Deactivate(draft, "A reason", Actor, Now), "DeactivationNotAllowed");
        Expect(root.Deactivate(published, " ", Actor, Now), "DeactivationReasonRequired");
        Assert.True(root.Deactivate(published, " A reason ", Actor, Now).IsSuccess);
        Assert.Equal("A reason", published.DeactivationReason);
        Assert.Equal(LegalDocumentVersionStatus.Deactivated, published.GetStatus(root.CurrentPublishedVersionId));
        Assert.Equal(LegalDocumentVersionStatus.Draft, draft.GetStatus(root.CurrentPublishedVersionId));
        Assert.Null(root.CurrentPublishedVersionId);
        Expect(root.Publish(published, null, Complete, true, Actor, Now), "PublishNotAllowed");
        Assert.True(root.Publish(draft, null, Complete, true, Actor, Now).IsSuccess);
    }

    [Fact]
    public void OnlyAPreviouslyPublishedVersionOfTheSameTypeCanSupplyContent()
    {
        var root = Refund();
        var draft = Draft(root);
        Expect(root.CreateDraft(false, draft, Complete, Actor, Now), "InvalidSourceVersion");
        var other = LegalDocument.CreateFixed(LegalDocumentType.PrivacyPolicy, Now).Value;
        var otherVersion = Draft(other);
        Assert.True(other.Publish(otherVersion, null, Complete, true, Actor, Now).IsSuccess);
        Expect(root.CreateDraft(false, otherVersion, Complete, Actor, Now), "InvalidSourceVersion");
        Assert.True(root.DeleteDraft(draft, Actor, Now).IsSuccess);
        Expect(root.CreateDraft(false, draft, Complete, Actor, Now), "InvalidSourceVersion");
    }

    [Fact]
    public void AFailedPublishPreservesCurrentAndDraft()
    {
        var root = Refund();
        var version = Draft(root);
        Expect(root.Publish(version, null, Complete, false, Actor, Now), "IncompleteContent");
        Expect(root.Publish(version, null, Complete with { TitleEn = "" }, true, Actor, Now), "IncompleteContent");
        Expect(root.Publish(version, null, Complete with { ContentAr = "" }, true, Actor, Now), "IncompleteContent");
        Expect(root.EditDraft(version, Complete with { TitleEn = new string('A', 251) }, Actor, Now), "ContentTooLarge");
        Assert.Equal(1L, root.Revision);
        Assert.Null(version.PublishedOnUtc);
        Assert.Null(root.CurrentPublishedVersionId);
        Assert.True(root.EditDraft(version, Complete, Actor, Now).IsSuccess);
        Assert.Equal("Title", version.TitleEn);
        Assert.True(root.EditDraft(version, LegalDocumentText.Empty, Actor, Now).IsSuccess);
        Assert.Equal(LegalDocumentText.Empty, version.GetText());
    }

    [Fact]
    public void VersionCounterExhaustionReturnsConflictBeforeIncrementing()
    {
        var root = Refund();
        typeof(LegalDocument).GetProperty(nameof(LegalDocument.LastVersionNumber))!.SetValue(root, int.MaxValue);
        Expect(root.CreateDraft(false, null, Complete, Actor, Now), "VersionLimitReached");
        Assert.Equal(int.MaxValue, root.LastVersionNumber);
        Assert.Equal(0L, root.Revision);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AQID")]
    [InlineData("AAAAAAAAAAA")]
    [InlineData("AAAAAAAAAAB=")]
    [InlineData("\"AAAAAAAAAAA=\"")]
    public void BodyTokensRequireCanonicalEightByteBase64(string? token) =>
        Assert.False(LegalDocumentInput.TryDecode(token, out _));

    [Theory]
    [InlineData("*")]
    [InlineData("W/\"AAAAAAAAAAA=\"")]
    [InlineData("\"AAAAAAAAAAA=\", \"AAAAAAAAAAA=\"")]
    [InlineData("AAAAAAAAAAA=")]
    public void DeleteRejectsNonStrongEtags(string token) =>
        Assert.False(LegalDocumentInput.TryDecode(LegalDocumentInput.ExtractETag(token), out _));

    [Fact]
    public void StrongEntityTagDecodesToExactLength()
    {
        Assert.True(LegalDocumentInput.TryDecode(LegalDocumentInput.ExtractETag(" \"AAAAAAAAAAA=\" "), out var value));
        Assert.Equal(8, value.Length);
    }

    [Fact]
    public void HistoryValidatorRejectsOffsetOverflowAndNumericStatus()
    {
        var validator = new HistoryValidator();
        Assert.True(validator.Validate(new GetAdminLegalDocumentVersionsQuery("RefundPolicy", "archived", 1, 100)).IsValid);
        Assert.False(validator.Validate(new GetAdminLegalDocumentVersionsQuery("4", "3", int.MaxValue, 100)).IsValid);
    }

    private static LegalDocument Refund() => LegalDocument.CreateFixed(LegalDocumentType.RefundPolicy, Now).Value;
    private static LegalDocumentVersion Draft(LegalDocument root) =>
        root.CreateDraft(false, null, LegalDocumentText.Empty, Actor, Now).Value;

    private static void Expect<T>(Result<T> result, string code) =>
        Assert.Equal($"LegalDocument.{code}", Assert.Single(result.Errors).Code);

    private static void Expect(Result result, string code) =>
        Assert.Equal($"LegalDocument.{code}", Assert.Single(result.Errors).Code);
}

public sealed class LegalDocumentSanitizerTests
{
    private readonly LegalDocumentHtmlSanitizer _sanitizer = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void RetainsRichTextBilingualContentAndAllowedAttributes()
    {
        const string input = """
            <h2 dir="rtl">عنوان</h2><p align="center">Text <em>and emphasis</em></p>
            <ol><li>Item</li></ol><table><tr><td colspan="2">Cell</td></tr></table>
            <a href="https://example.test/legal" title="Source">Link</a>
            """;
        var value = _sanitizer.Sanitize(input, Ct).Value;
        Assert.True(value.HasMeaningfulText);
        Assert.Contains("<h2 dir=\"rtl\">عنوان</h2>", value.Html, StringComparison.Ordinal);
        Assert.Contains("<p align=\"center\">", value.Html, StringComparison.Ordinal);
        Assert.Contains("<tbody>", value.Html, StringComparison.Ordinal);
        Assert.Contains("colspan=\"2\"", value.Html, StringComparison.Ordinal);
        Assert.Contains("https://example.test/legal", value.Html, StringComparison.Ordinal);
        Assert.Equal(value, _sanitizer.Sanitize(value.Html, Ct).Value);
    }

    [Fact]
    public void RemovesExecutableAndForeignMarkupAndRestrictsAttributeValues()
    {
        const string input = """
            <p id="no" name="no" class="no" onclick="no" style="color: red" dir="bad">Readable</p>
            <script>removed-script</script><style>removed-css</style><iframe>removed-frame</iframe>
            <svg><title>removed-svg</title></svg><math><mtext>removed-math</mtext></math>
            <template><p>removed-template</p></template><img src="https://example.test/image">
            <a href="jav&#x61;script:void(0)" target="_blank">Encoded</a><a href="//example.test">Relative</a>
            <table><tr><td rowspan="101" colspan="0">Cell</td></tr></table>
            """;
        var value = _sanitizer.Sanitize(input, Ct).Value;
        Assert.True(value.HasMeaningfulText);
        string[] stripped = ["removed-", "<img", "<svg", "<math", "<script", "href=", "onclick=", "style=", "id=",
            "name=", "class=", "dir=", "target=", "rowspan=", "colspan="];
        Assert.All(stripped, item => Assert.DoesNotContain(item, value.Html, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("<p>Readable</p>", value.Html, StringComparison.Ordinal);
        Assert.Equal(value, _sanitizer.Sanitize(value.Html, Ct).Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<p><br></p>")]
    [InlineData("<p>&nbsp;&#8203;&#65279;</p>")]
    [InlineData("<table><tr><td> </td></tr></table>")]
    [InlineData("<script>removed</script>")]
    public void EmptyMarkupIsNotMeaningful(string input) =>
        Assert.False(_sanitizer.Sanitize(input, Ct).Value.HasMeaningfulText);

    [Fact]
    public void InputAndSerializedOutputAreBounded()
    {
        Assert.True(_sanitizer.Sanitize(new string('a', LegalDocumentText.ContentLimit), Ct).IsSuccess);
        foreach (var text in new[]
                 { new string('a', LegalDocumentText.ContentLimit + 1), new string('&', LegalDocumentText.ContentLimit) })
        {
            var result = _sanitizer.Sanitize(text, Ct);
            Assert.Equal("LegalDocument.ContentTooLarge", Assert.Single(result.Errors).Code);
        }
    }

    [Fact]
    public void MalformedAndDeepMarkupProducesABoundedStableFragment()
    {
        var text = string.Concat(Enumerable.Repeat("<div>", 150)) + "mixed <strong>text";
        var value = _sanitizer.Sanitize(text, Ct).Value;
        Assert.True(value.HasMeaningfulText);
        Assert.Equal(value, _sanitizer.Sanitize(value.Html, Ct).Value);
    }
}
