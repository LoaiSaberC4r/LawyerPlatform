using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Domain.AboutUs;

public static class AboutUsErrors
{
    public static Error SectionNotFound => Error.NotFound("AboutUs.SectionNotFound", ErrorMessage.AboutUsSectionNotFound);
    public static Error ServiceNotFound => Error.NotFound("AboutUs.ServiceNotFound", ErrorMessage.AboutUsServiceNotFound);
    public static Error InvalidSection => Error.Validation("AboutUs.InvalidSection", ErrorMessage.AboutUsInvalidSection);
    public static Error InvalidTitle => Error.Validation("AboutUs.InvalidTitle", ErrorMessage.AboutUsInvalidTitle);
    public static Error TitleTooLong => Error.Validation("AboutUs.TitleTooLong", ErrorMessage.AboutUsTitleTooLong);
    public static Error ContentTooLong => Error.Validation("AboutUs.ContentTooLong", ErrorMessage.AboutUsContentTooLong);
    public static Error DescriptionTooLong => Error.Validation("AboutUs.DescriptionTooLong", ErrorMessage.AboutUsDescriptionTooLong);
    public static Error InvalidHtmlContent => Error.Validation("AboutUs.InvalidHtmlContent", ErrorMessage.AboutUsInvalidHtmlContent);
    public static Error BilingualContentRequired => Error.Validation("AboutUs.BilingualContentRequired", ErrorMessage.AboutUsBilingualContentRequired);
    public static Error ServiceLimitReached => Error.Conflict("AboutUs.ServiceLimitReached", ErrorMessage.AboutUsServiceLimitReached);
    public static Error InvalidDisplayOrder => Error.Validation("AboutUs.InvalidDisplayOrder", ErrorMessage.AboutUsInvalidDisplayOrder);
    public static Error InvalidReorderItems => Error.Validation("AboutUs.InvalidReorderItems", ErrorMessage.AboutUsInvalidReorderItems);
    public static Error DuplicateIds => Error.Validation("AboutUs.DuplicateIds", ErrorMessage.AboutUsDuplicateIds);
    public static Error DuplicateDisplayOrders => Error.Validation("AboutUs.DuplicateDisplayOrders", ErrorMessage.AboutUsDuplicateDisplayOrders);
    public static Error InvalidRowVersion => Error.Validation("AboutUs.InvalidRowVersion", ErrorMessage.AboutUsInvalidRowVersion);
    public static Error ConcurrencyConflict => Error.Conflict("AboutUs.ConcurrencyConflict", ErrorMessage.AboutUsConcurrencyConflict);
    public static Error ServiceMustBeInactive => Error.Conflict("AboutUs.ServiceMustBeInactive", ErrorMessage.AboutUsServiceMustBeInactive);
    public static Error DeletionReasonRequired => Error.Validation("AboutUs.DeletionReasonRequired", ErrorMessage.AboutUsDeletionReasonRequired);
    public static Error DeletionReasonTooLong => Error.Validation("AboutUs.DeletionReasonTooLong", ErrorMessage.AboutUsDeletionReasonTooLong);
    public static Error PermanentDeletionConfirmationRequired => Error.Validation("AboutUs.PermanentDeletionConfirmationRequired", ErrorMessage.AboutUsPermanentDeletionConfirmationRequired);
    public static Error ImageNotFound => Error.NotFound("AboutUs.ImageNotFound", ErrorMessage.AboutUsImageNotFound);
    public static Error InvalidImage => Error.Validation("AboutUs.InvalidImage", ErrorMessage.AboutUsInvalidImage);
    public static Error ImageTooLarge => Error.Validation("AboutUs.ImageTooLarge", ErrorMessage.AboutUsImageTooLarge);
    public static Error InvalidImageDimensions => Error.Validation("AboutUs.InvalidImageDimensions", ErrorMessage.AboutUsInvalidImageDimensions);
    public static Error StorageUnavailable => Error.Infra("AboutUs.StorageUnavailable", ErrorMessage.AboutUsStorageUnavailable);
}
