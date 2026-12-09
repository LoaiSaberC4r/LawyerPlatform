using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Features.PublicLegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;

namespace LawyerPlatform.Application.Features.AdminLegalDocuments;

internal static class LegalDocumentInput
{
    public static bool TryParse<T>(string? value, out T parsed) where T : struct, Enum
    {
        foreach (var candidate in Enum.GetValues<T>())
        {
            if (string.Equals(value, candidate.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                parsed = candidate;
                return true;
            }
        }

        parsed = default;
        return false;
    }

    public static bool TryDecode(string? token, out byte[] bytes)
    {
        bytes = [];
        return token?.Length == 12 && RowVersionCodec.TryDecode(token, out bytes) && bytes.Length == 8 &&
            string.Equals(RowVersionCodec.Encode(bytes), token, StringComparison.Ordinal);
    }

    public static string? ExtractETag(string? header)
    {
        var value = header?.Trim();
        return value is { Length: 14 } && value.StartsWith('"') && value.EndsWith('"') ? value[1..^1] : null;
    }

    public static IRuleBuilderOptions<T, TProperty> WithLegalError<T, TProperty>(
        this IRuleBuilderOptions<T, TProperty> rule, Func<Error> error) =>
        rule.WithErrorCode(error().Code).WithMessage(_ => error().Message);
}

// Resource-specific errors are also checked by the handlers so non-HTTP callers get the same guards.
internal sealed class HistoryValidator : AbstractValidator<GetAdminLegalDocumentVersionsQuery>
{
    public HistoryValidator()
    {
        RuleFor(request => request.DocumentType).Must(value => LegalDocumentInput.TryParse<LegalDocumentType>(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidType);
        RuleFor(request => request.Status)
            .Must(value => value is null || LegalDocumentInput.TryParse<LegalDocumentVersionStatus>(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidStatus);
        RuleFor(request => request.PageSize).InclusiveBetween(1, 100);
        RuleFor(request => request.PageNumber).GreaterThan(0).Must((request, page) =>
            ((long)page - 1) * request.PageSize <= int.MaxValue);
    }
}

internal sealed class DetailValidator : AbstractValidator<GetAdminLegalDocumentVersionQuery>
{
    public DetailValidator()
    {
        RuleFor(request => request.DocumentType).Must(value => LegalDocumentInput.TryParse<LegalDocumentType>(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidType);
        RuleFor(request => request.VersionId).NotEmpty();
    }
}

internal sealed class CreateVersionValidator : AbstractValidator<CreateLegalDocumentVersionCommand>
{
    public CreateVersionValidator()
    {
        RuleFor(request => request.DocumentType).Must(value => LegalDocumentInput.TryParse<LegalDocumentType>(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidType);
        RuleFor(request => request.SourceVersionId).Must(value => value != Guid.Empty)
            .WithLegalError(() => LegalDocumentErrors.InvalidSourceVersion);
    }
}

internal sealed class UpdateDraftValidator : AbstractValidator<UpdateLegalDocumentDraftCommand>
{
    public UpdateDraftValidator()
    {
        RuleFor(request => request.DocumentType).Must(value => LegalDocumentInput.TryParse<LegalDocumentType>(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidType);
        RuleFor(request => request.VersionId).NotEmpty();
        RuleFor(request => request.RowVersion).Must(value => LegalDocumentInput.TryDecode(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidRowVersion);
        RuleFor(request => request.TitleAr).MaximumLength(LegalDocumentText.TitleLimit);
        RuleFor(request => request.TitleEn).MaximumLength(LegalDocumentText.TitleLimit);
        RuleFor(request => request.ChangeSummary).MaximumLength(LegalDocumentText.SummaryLimit);
        RuleFor(request => request.ContentAr).MaximumLength(LegalDocumentText.ContentLimit)
            .WithLegalError(() => LegalDocumentErrors.ContentTooLarge);
        RuleFor(request => request.ContentEn).MaximumLength(LegalDocumentText.ContentLimit)
            .WithLegalError(() => LegalDocumentErrors.ContentTooLarge);
    }
}

internal sealed class PublishVersionValidator : AbstractValidator<PublishLegalDocumentVersionCommand>
{
    public PublishVersionValidator()
    {
        RuleFor(request => request.DocumentType).Must(value => LegalDocumentInput.TryParse<LegalDocumentType>(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidType);
        RuleFor(request => request.VersionId).NotEmpty();
        RuleFor(request => request.RowVersion).Must(value => LegalDocumentInput.TryDecode(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidRowVersion);
    }
}

internal sealed class DeactivateVersionValidator : AbstractValidator<DeactivateLegalDocumentVersionCommand>
{
    public DeactivateVersionValidator()
    {
        RuleFor(request => request.DocumentType).Must(value => LegalDocumentInput.TryParse<LegalDocumentType>(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidType);
        RuleFor(request => request.VersionId).NotEmpty();
        RuleFor(request => request.RowVersion).Must(value => LegalDocumentInput.TryDecode(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidRowVersion);
        RuleFor(request => request.Reason).Must(value => !string.IsNullOrWhiteSpace(value))
            .WithLegalError(() => LegalDocumentErrors.DeactivationReasonRequired);
        RuleFor(request => request.Reason).MaximumLength(LegalDocumentText.ReasonLimit);
    }
}

internal sealed class DeleteDraftValidator : AbstractValidator<DeleteLegalDocumentDraftCommand>
{
    public DeleteDraftValidator()
    {
        RuleFor(request => request.DocumentType).Must(value => LegalDocumentInput.TryParse<LegalDocumentType>(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidType);
        RuleFor(request => request.VersionId).NotEmpty();
        RuleFor(request => request.IfMatch).Must(value => LegalDocumentInput.TryDecode(LegalDocumentInput.ExtractETag(value), out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidRowVersion);
    }
}

internal sealed class PublicDocumentValidator : AbstractValidator<GetPublishedLegalDocumentQuery>
{
    public PublicDocumentValidator()
    {
        RuleFor(request => request.DocumentType).Must(value => LegalDocumentInput.TryParse<LegalDocumentType>(value, out _))
            .WithLegalError(() => LegalDocumentErrors.InvalidType);
    }
}
