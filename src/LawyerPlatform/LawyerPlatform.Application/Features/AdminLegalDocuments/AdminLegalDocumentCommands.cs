using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.LegalDocuments;

namespace LawyerPlatform.Application.Features.AdminLegalDocuments;

internal sealed class AdminLegalDocumentCommands(
    ILegalDocumentWriteStore store,
    ILegalDocumentHtmlSanitizer sanitizer,
    ICurrentUser currentUser,
    IDateTimeProvider clock,
    IConcurrencyTokenManager concurrency,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork,
    AdministrativeAuditWriter audit,
    ILegalAgreementPublicationGuard publicationGuard)
    : ICommandHandler<CreateLegalDocumentVersionCommand, AdminLegalDocumentVersionResponse>,
        ICommandHandler<UpdateLegalDocumentDraftCommand, AdminLegalDocumentVersionResponse>,
        ICommandHandler<PublishLegalDocumentVersionCommand, AdminLegalDocumentVersionResponse>,
        ICommandHandler<DeactivateLegalDocumentVersionCommand, AdminLegalDocumentVersionResponse>,
        ICommandHandler<DeleteLegalDocumentDraftCommand, bool>
{
    public async Task<Result<AdminLegalDocumentVersionResponse>> Handle(
        CreateLegalDocumentVersionCommand request, CancellationToken cancellationToken)
    {
        if (!LegalDocumentInput.TryParse<LegalDocumentType>(request.DocumentType, out var type))
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(LegalDocumentErrors.InvalidType);
        }

        var creation = await store.LoadForCreationAsync(type, request.SourceVersionId, cancellationToken);
        if (creation is null)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(LegalDocumentErrors.NotFound);
        }
        if (creation.HasDraft)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(LegalDocumentErrors.DraftAlreadyExists);
        }
        if (request.SourceVersionId.HasValue && creation.Source is null)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(LegalDocumentErrors.InvalidSourceVersion);
        }

        var sourceText = creation.Source?.GetText() ?? LegalDocumentText.Empty;
        var sanitized = Sanitize(sourceText, cancellationToken);
        if (sanitized.IsFailure)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(sanitized.Errors);
        }

        var document = creation.Document;
        var created = document.CreateDraft(creation.HasDraft, creation.Source, sanitized.Value.Text, Actor(), clock.UtcNow);
        if (created.IsFailure)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(created.Errors);
        }

        var version = created.Value;
        store.AddVersion(version);
        await WriteAuditAsync("Created", document, version, null, cancellationToken,
            relatedVersion: creation.Source);
        return await SaveAsync(document, version, cancellationToken);
    }

    public async Task<Result<AdminLegalDocumentVersionResponse>> Handle(
        UpdateLegalDocumentDraftCommand request, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(request.DocumentType, request.VersionId, request.RowVersion, false, cancellationToken);
        if (loaded.IsFailure)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(loaded.Errors);
        }

        var (document, version, _) = loaded.Value;
        var previousText = version.GetText();
        var raw = new LegalDocumentText(request.TitleAr ?? "", request.TitleEn ?? "",
            request.ContentAr ?? "", request.ContentEn ?? "", request.ChangeSummary ?? "");
        var sanitized = Sanitize(raw, cancellationToken);
        if (sanitized.IsFailure)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(sanitized.Errors);
        }

        var edited = document.EditDraft(version, sanitized.Value.Text, Actor(), clock.UtcNow);
        if (edited.IsFailure)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(edited.Errors);
        }

        // Audit interception ignores timestamp-only changes. Force a version UPDATE even on a no-op.
        concurrency.MarkPropertyModified(version, item => item.ModifiedByUserId);
        await WriteAuditAsync("Updated", document, version, LegalDocumentVersionStatus.Draft, cancellationToken,
            previousText: previousText);
        return await SaveAsync(document, version, cancellationToken);
    }

    public async Task<Result<AdminLegalDocumentVersionResponse>> Handle(
        PublishLegalDocumentVersionCommand request, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(request.DocumentType, request.VersionId, request.RowVersion, true, cancellationToken, lockPublication: true);
        if (loaded.IsFailure)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(loaded.Errors);
        }

        var (document, version, current) = loaded.Value;
        var previousText = version.GetText();
        var sanitized = Sanitize(previousText, cancellationToken);
        if (sanitized.IsFailure)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(sanitized.Errors);
        }

        var (text, meaningful) = sanitized.Value;
        var published = document.Publish(version, current, text, meaningful, Actor(), clock.UtcNow);
        if (published.IsFailure)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(published.Errors);
        }

        if (current is not null)
        {
            await WriteAuditAsync("Archived", document, current, LegalDocumentVersionStatus.Published,
                cancellationToken, relatedVersion: version);
        }
        await WriteAuditAsync("Published", document, version, LegalDocumentVersionStatus.Draft,
            cancellationToken, relatedVersion: current, previousText: previousText);
        return await SaveAsync(document, version, cancellationToken);
    }

    public async Task<Result<AdminLegalDocumentVersionResponse>> Handle(
        DeactivateLegalDocumentVersionCommand request, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(request.DocumentType, request.VersionId, request.RowVersion, false, cancellationToken, lockPublication: true);
        if (loaded.IsFailure)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(loaded.Errors);
        }

        var (document, version, _) = loaded.Value;
        var deactivated = document.Deactivate(version, request.Reason, Actor(), clock.UtcNow);
        if (deactivated.IsFailure)
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(deactivated.Errors);
        }

        await WriteAuditAsync("Deactivated", document, version, LegalDocumentVersionStatus.Published, cancellationToken);
        return await SaveAsync(document, version, cancellationToken);
    }

    public async Task<Result<bool>> Handle(DeleteLegalDocumentDraftCommand request, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(request.DocumentType, request.VersionId,
            LegalDocumentInput.ExtractETag(request.IfMatch), false, cancellationToken);
        if (loaded.IsFailure)
        {
            return Result<bool>.Fail(loaded.Errors);
        }

        var (document, version, _) = loaded.Value;
        var deleted = document.DeleteDraft(version, Actor(), clock.UtcNow);
        if (deleted.IsFailure)
        {
            return Result<bool>.Fail(deleted.Errors);
        }

        await WriteAuditAsync("Deleted", document, version, LegalDocumentVersionStatus.Draft, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }

    private async Task<Result<(LegalDocument Document, LegalDocumentVersion Version, LegalDocumentVersion? Current)>> LoadAsync(
        string documentType, Guid versionId, string? token, bool includeCurrent, CancellationToken cancellationToken,
        bool lockPublication = false)
    {
        if (!LegalDocumentInput.TryParse<LegalDocumentType>(documentType, out var type))
        {
            return MutationFailure(LegalDocumentErrors.InvalidType);
        }
        if (!LegalDocumentInput.TryDecode(token, out var rowVersion))
        {
            return MutationFailure(LegalDocumentErrors.InvalidRowVersion);
        }

        if (lockPublication && await publicationGuard.AcquireExclusiveAsync(type, cancellationToken) is { } error)
        {
            return MutationFailure(error);
        }

        var loaded = await store.LoadForMutationAsync(type, versionId, includeCurrent, cancellationToken);
        if (loaded is null)
        {
            return MutationFailure(LegalDocumentErrors.NotFound);
        }
        if (loaded.Target is not { } version)
        {
            return MutationFailure(LegalDocumentErrors.VersionNotFound);
        }
        if (!rowVersion.AsSpan().SequenceEqual(version.RowVersion))
        {
            return MutationFailure(LegalDocumentErrors.ConcurrencyConflict);
        }

        concurrency.SetOriginalRowVersion(version, rowVersion);
        // EF tracks the original root token from the load. Revision changes force its update.
        return Result<(LegalDocument, LegalDocumentVersion, LegalDocumentVersion?)>.Ok(
            (loaded.Document, version, loaded.Current));
    }

    private static Result<(LegalDocument, LegalDocumentVersion, LegalDocumentVersion?)> MutationFailure(Error error) =>
        Result<(LegalDocument, LegalDocumentVersion, LegalDocumentVersion?)>.Fail(error);

    private Result<(LegalDocumentText Text, bool Meaningful)> Sanitize(
        LegalDocumentText input, CancellationToken cancellationToken)
    {
        var ar = sanitizer.Sanitize(input.ContentAr, cancellationToken);
        if (ar.IsFailure)
        {
            return Result<(LegalDocumentText, bool)>.Fail(ar.Errors);
        }
        var en = sanitizer.Sanitize(input.ContentEn, cancellationToken);
        if (en.IsFailure)
        {
            return Result<(LegalDocumentText, bool)>.Fail(en.Errors);
        }

        var text = input with { ContentAr = ar.Value.Html, ContentEn = en.Value.Html };
        var meaningful = ar.Value.HasMeaningfulText && en.Value.HasMeaningfulText &&
            HasMeaningfulText(input.TitleAr) && HasMeaningfulText(input.TitleEn);
        return Result<(LegalDocumentText, bool)>.Ok((text, meaningful));
    }

    private static bool HasMeaningfulText(string text) => text.EnumerateRunes().Any(rune =>
        System.Text.Rune.GetUnicodeCategory(rune) is
            System.Globalization.UnicodeCategory.UppercaseLetter or System.Globalization.UnicodeCategory.LowercaseLetter or
            System.Globalization.UnicodeCategory.TitlecaseLetter or System.Globalization.UnicodeCategory.ModifierLetter or
            System.Globalization.UnicodeCategory.OtherLetter or System.Globalization.UnicodeCategory.DecimalDigitNumber or
            System.Globalization.UnicodeCategory.LetterNumber or System.Globalization.UnicodeCategory.OtherNumber or
            System.Globalization.UnicodeCategory.MathSymbol or System.Globalization.UnicodeCategory.CurrencySymbol or
            System.Globalization.UnicodeCategory.OtherSymbol);

    private Task WriteAuditAsync(string action, LegalDocument document, LegalDocumentVersion version,
        LegalDocumentVersionStatus? previousStatus, CancellationToken cancellationToken,
        LegalDocumentVersion? relatedVersion = null, LegalDocumentText? previousText = null) =>
        audit.AddAsync($"LegalDocumentVersion.{action}", nameof(LegalDocumentVersion), version.Id, cancellationToken,
            oldValues: previousStatus is null ? null : new { Status = previousStatus.ToString(), IsDeleted = false },
            newValues: new
            {
                DocumentType = document.DocumentType.ToString(),
                version.VersionNumber,
                Status = version.GetStatus(document.CurrentPublishedVersionId).ToString(),
                version.IsDeleted,
                version.SourceVersionId,
                RelatedVersionId = relatedVersion?.Id,
                RelatedVersionNumber = relatedVersion?.VersionNumber,
                TitleChanged = previousText is not null &&
                    (previousText.TitleAr != version.TitleAr || previousText.TitleEn != version.TitleEn),
                ContentChanged = previousText is not null &&
                    (previousText.ContentAr != version.ContentAr || previousText.ContentEn != version.ContentEn),
                SummaryChanged = previousText is not null && previousText.ChangeSummary != version.ChangeSummary,
                HasReason = version.DeactivationReason is not null
            });

    private async Task<Result<AdminLegalDocumentVersionResponse>> SaveAsync(
        LegalDocument document, LegalDocumentVersion version, CancellationToken cancellationToken)
    {
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<AdminLegalDocumentVersionResponse>.Ok(new(
            version.Id, document.Id, document.DocumentType.ToString(), version.VersionNumber,
            version.GetStatus(document.CurrentPublishedVersionId).ToString(), version.TitleAr, version.TitleEn,
            version.ContentAr, version.ContentEn, version.ChangeSummary, version.SourceVersionId,
            version.CreatedByUserId, version.CreatedOnUtc, version.ModifiedByUserId, version.ModifiedOnUtc,
            version.PublishedByUserId, version.PublishedOnUtc, version.EffectiveFromUtc, version.EffectiveToUtc,
            version.EndedByUserId, version.DeactivationReason, RowVersionCodec.Encode(version.RowVersion)));
    }

    private Guid Actor() => currentUser.UserId ??
        throw new InvalidOperationException("Legal document changes require an authenticated actor.");
}
