using BuildingBlock.Domain.EntitiesHelper;
using BuildingBlock.Domain.Primitive;
using BuildingBlock.Domain.Results;

namespace LawyerPlatform.Domain.AboutUs;

public sealed class AboutUsService : AggregateRoot<Guid>, IAuditableEntity, IAboutUsItem
{
    private AboutUsService() { }

    public Guid SectionId { get; private set; }
    public string? TitleAr { get; private set; }
    public string? TitleEn { get; private set; }
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }
    public string? ImageStorageKey { get; private set; }
    public bool IsActive { get; private set; }
    public int DisplayOrder { get; private set; }
    public DateTime CreatedOnUtc { get; set; }
    public DateTime? ModifiedOnUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];

    public static Result<AboutUsService> Create(AboutUsContent content, int order, DateTime createdOnUtc)
    {
        var item = new AboutUsService { Id = Guid.NewGuid(), SectionId = AboutUsSection.ServicesId, CreatedOnUtc = createdOnUtc };
        var position = item.ChangeDisplayOrder(order);
        if (position.IsFailure) return Result<AboutUsService>.Fail(position.Errors);
        var update = item.UpdateContent(content);
        return update.IsFailure ? Result<AboutUsService>.Fail(update.Errors) : Result<AboutUsService>.Ok(item);
    }

    public Result UpdateContent(AboutUsContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Validate(true) is { } error) return Result.Fail(error);
        TitleAr = AboutUsContent.Normalize(content.TitleAr);
        TitleEn = AboutUsContent.Normalize(content.TitleEn);
        DescriptionAr = content.Arabic.Html;
        DescriptionEn = content.English.Html;
        IsActive = content.IsActive;
        return Result.Ok();
    }

    public Result ChangeDisplayOrder(int order)
    {
        if (order is < 1 or > AboutUsLimits.MaximumServices) return Result.Fail(AboutUsErrors.InvalidDisplayOrder);
        DisplayOrder = order;
        return Result.Ok();
    }

    public Result CanDelete() => IsActive ? Result.Fail(AboutUsErrors.ServiceMustBeInactive) : Result.Ok();

    public void ReplaceImage(string storageKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        ImageStorageKey = storageKey;
    }

    public void RemoveImage() => ImageStorageKey = null;
}
