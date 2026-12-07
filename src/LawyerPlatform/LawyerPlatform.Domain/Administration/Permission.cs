using BuildingBlock.Domain.EntitiesHelper;

namespace LawyerPlatform.Domain.Administration;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711", Justification = "Permission is the RBAC domain term.")]
public sealed class Permission : AggregateRoot<Guid>
{
    private Permission()
    {
    }

    public Permission(string code) : base(Guid.NewGuid())
    {
        Code = code;
    }

    public string Code { get; private set; } = string.Empty;
    public string Module { get; private set; } = string.Empty;
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public string DescriptionAr { get; private set; } = string.Empty;
    public string DescriptionEn { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }
    public int DisplayOrder { get; private set; }

    public void Synchronize(string module, string nameAr, string nameEn, string descriptionAr,
        string descriptionEn, int displayOrder, bool isActive)
    {
        Module = module;
        NameAr = nameAr;
        NameEn = nameEn;
        DescriptionAr = descriptionAr;
        DescriptionEn = descriptionEn;
        DisplayOrder = displayOrder;
        IsActive = isActive;
    }

    public void Retire() => IsActive = false;
}
