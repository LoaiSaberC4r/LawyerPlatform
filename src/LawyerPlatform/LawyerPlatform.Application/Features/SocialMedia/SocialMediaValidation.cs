using FluentValidation;
using FluentValidation.Results;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Domain.SocialMedia;

namespace LawyerPlatform.Application.Features.SocialMedia;

internal sealed class UpdateSocialMediaLinkValidator : AbstractValidator<UpdateSocialMediaLinkCommand>
{
    public UpdateSocialMediaLinkValidator()
    {
        RuleFor(command => command.Id).NotEmpty().WithError(() => SocialMediaErrors.InvalidPlatformSelection);
        RuleFor(command => command.RowVersion).Must(SocialMediaValidation.ValidVersion).WithError(() => SocialMediaErrors.InvalidRowVersion);
        RuleFor(command => command.Url).Custom((url, context) =>
        {
            if (SocialMediaLink.ValidateUrl(url, context.InstanceToValidate.IsActive) is { } error)
                context.AddFailure(new ValidationFailure(context.PropertyPath, error.Message) { ErrorCode = error.Code });
        });
    }
}

internal static class SocialMediaValidation
{
    internal static bool ValidVersion(string? token) =>
        token?.Length == 12 && RowVersionCodec.TryDecode(token, out var bytes) && bytes.Length == 8 &&
        RowVersionCodec.Encode(bytes) == token;
}

internal sealed class ReorderSocialMediaLinksValidator : AbstractValidator<ReorderSocialMediaLinksCommand>
{
    public ReorderSocialMediaLinksValidator()
    {
        RuleFor(command => command.Items).Cascade(CascadeMode.Stop)
            .Must(items => items?.Count == SocialMediaLink.PlatformCount)
            .WithError(() => SocialMediaErrors.InvalidReorderItemsCount)
            .Must(items => items!.All(item => item is not null && item.Id != Guid.Empty))
            .WithError(() => SocialMediaErrors.InvalidPlatformSelection)
            .Must(items => items!.DistinctBy(item => item.Id).Count() == SocialMediaLink.PlatformCount)
            .WithError(() => SocialMediaErrors.DuplicatePlatformIds)
            .Must(items => items!.All(item => item.DisplayOrder is >= 1 and <= SocialMediaLink.PlatformCount))
            .WithError(() => SocialMediaErrors.InvalidDisplayOrder)
            .Must(items => items!.DistinctBy(item => item.DisplayOrder).Count() == SocialMediaLink.PlatformCount)
            .WithError(() => SocialMediaErrors.DuplicateDisplayOrders)
            .Must(items => items!.All(item => SocialMediaValidation.ValidVersion(item.RowVersion)))
            .WithError(() => SocialMediaErrors.InvalidRowVersion);
    }
}
