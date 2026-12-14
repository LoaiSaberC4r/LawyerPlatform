using FluentValidation;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Domain.AboutUs;

namespace LawyerPlatform.Application.Features.AboutUs;

internal static class AboutUsValidation
{
    internal static bool ValidVersion(string? token) =>
        token?.Length == 12 && RowVersionCodec.TryDecode(token, out var bytes) && bytes.Length == 8 &&
        RowVersionCodec.Encode(bytes) == token;
}

internal sealed class AboutUsInputValidator : AbstractValidator<AboutUsInput>
{
    public AboutUsInputValidator()
    {
        RuleFor(x => x.TitleAr).Must(x => x?.Trim().Length is null or <= AboutUsLimits.MaximumTitleLength)
            .WithError(() => AboutUsErrors.TitleTooLong);
        RuleFor(x => x.TitleEn).Must(x => x?.Trim().Length is null or <= AboutUsLimits.MaximumTitleLength)
            .WithError(() => AboutUsErrors.TitleTooLong);
        RuleFor(x => x).Must(x => AboutUsContent.PlainText(x.TitleAr?.Trim()) && AboutUsContent.PlainText(x.TitleEn?.Trim()))
            .WithError(() => AboutUsErrors.InvalidTitle);
    }
}

internal sealed class CreateAboutUsValidator : AbstractValidator<CreateAboutUsServiceCommand>
{
    public CreateAboutUsValidator()
    {
        RuleFor(x => x.Input).SetValidator(new AboutUsInputValidator());
    }
}

internal sealed class UpdateAboutUsValidator : AbstractValidator<UpdateAboutUsCommand>
{
    public UpdateAboutUsValidator()
    {
        RuleFor(x => x.Input).SetValidator(new AboutUsInputValidator());
        RuleFor(x => x.RowVersion).Must(AboutUsValidation.ValidVersion).WithError(() => AboutUsErrors.InvalidRowVersion);
    }
}

internal sealed class DeleteAboutUsValidator : AbstractValidator<DeleteAboutUsServiceCommand>
{
    public DeleteAboutUsValidator()
    {
        RuleFor(x => x.RowVersion).Must(AboutUsValidation.ValidVersion).WithError(() => AboutUsErrors.InvalidRowVersion);
        RuleFor(x => x.ConfirmPermanentDeletion).Equal(true).WithError(() => AboutUsErrors.PermanentDeletionConfirmationRequired);
        RuleFor(x => x.Reason).Cascade(CascadeMode.Stop)
            .Must(x => AboutUsContent.Meaningful(x) && AboutUsContent.PlainText(x?.Trim()))
            .WithError(() => AboutUsErrors.DeletionReasonRequired)
            .Must(x => x!.Trim().Length <= AboutUsLimits.MaximumDeletionReasonLength)
            .WithError(() => AboutUsErrors.DeletionReasonTooLong);
    }
}

internal sealed class ReorderAboutUsValidator : AbstractValidator<ReorderAboutUsCommand>
{
    public ReorderAboutUsValidator()
    {
        RuleFor(x => x.Items).Cascade(CascadeMode.Stop)
            .Must((request, items) => request.Collection == AboutUsTarget.Sections
                ? items?.Count == AboutUsLimits.SectionCount : items?.Count <= AboutUsLimits.MaximumServices)
            .WithError(() => AboutUsErrors.InvalidReorderItems)
            .Must(items => items!.All(item => item is not null && item.Id != Guid.Empty))
            .WithError(() => AboutUsErrors.InvalidReorderItems)
            .Must(items => items!.DistinctBy(x => x.Id).Count() == items!.Count)
            .WithError(() => AboutUsErrors.DuplicateIds)
            .Must(items => items!.All(x => x.DisplayOrder >= 1 && x.DisplayOrder <= items!.Count))
            .WithError(() => AboutUsErrors.InvalidDisplayOrder)
            .Must(items => items!.DistinctBy(x => x.DisplayOrder).Count() == items!.Count)
            .WithError(() => AboutUsErrors.DuplicateDisplayOrders)
            .Must(items => items!.All(x => AboutUsValidation.ValidVersion(x.RowVersion)))
            .WithError(() => AboutUsErrors.InvalidRowVersion);
    }
}
