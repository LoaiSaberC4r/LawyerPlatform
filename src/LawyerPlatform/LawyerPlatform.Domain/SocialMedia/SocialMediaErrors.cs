using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Domain.SocialMedia;

public static class SocialMediaErrors
{
    public static Error NotFound => Error.NotFound("SocialMedia.NotFound", ErrorMessage.SocialMediaNotFound);
    public static Error InvalidUrl => Error.Validation("SocialMedia.InvalidUrl", ErrorMessage.SocialMediaInvalidUrl);
    public static Error UrlTooLong => Error.Validation("SocialMedia.UrlTooLong", ErrorMessage.SocialMediaUrlTooLong);
    public static Error UrlRequiredForActivation => Error.Validation("SocialMedia.UrlRequiredForActivation", ErrorMessage.SocialMediaUrlRequiredForActivation);
    public static Error InvalidRowVersion => Error.Validation("SocialMedia.InvalidRowVersion", ErrorMessage.SocialMediaInvalidRowVersion);
    public static Error ConcurrencyConflict => Error.Conflict("SocialMedia.ConcurrencyConflict", ErrorMessage.SocialMediaConcurrencyConflict);
    public static Error InvalidDisplayOrder => Error.Validation("SocialMedia.InvalidDisplayOrder", ErrorMessage.SocialMediaInvalidDisplayOrder);
    public static Error InvalidReorderItemsCount => Error.Validation("SocialMedia.InvalidReorderItemsCount", ErrorMessage.SocialMediaInvalidReorderItemsCount);
    public static Error DuplicatePlatformIds => Error.Validation("SocialMedia.DuplicatePlatformIds", ErrorMessage.SocialMediaDuplicatePlatformIds);
    public static Error DuplicateDisplayOrders => Error.Validation("SocialMedia.DuplicateDisplayOrders", ErrorMessage.SocialMediaDuplicateDisplayOrders);
    public static Error InvalidPlatformSelection => Error.Validation("SocialMedia.InvalidPlatformSelection", ErrorMessage.SocialMediaInvalidPlatformSelection);
}
