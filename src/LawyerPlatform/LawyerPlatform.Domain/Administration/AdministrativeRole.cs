using System.Text;
using BuildingBlock.Domain.EntitiesHelper;
using BuildingBlock.Domain.Results;

namespace LawyerPlatform.Domain.Administration;

public sealed class AdministrativeRole : AggregateRoot<Guid>
{
    private readonly List<AdministrativeRolePermission> _permissions = [];

    private AdministrativeRole()
    {
    }

    private AdministrativeRole(Guid id, Guid actorId, DateTime nowUtc) : base(id)
    {
        IsActive = true;
        CreatedByUserId = actorId;
        CreatedOnUtc = nowUtc;
    }

    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public string NormalizedNameAr { get; private set; } = string.Empty;
    public string NormalizedNameEn { get; private set; } = string.Empty;
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }
    public bool IsActive { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedOnUtc { get; private set; }
    public DateTime? ModifiedOnUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public IReadOnlyCollection<AdministrativeRolePermission> Permissions => _permissions.AsReadOnly();

    public static Result<AdministrativeRole> Create(
        string nameAr, string nameEn, string? descriptionAr, string? descriptionEn,
        IReadOnlyCollection<Permission> permissions, Guid actorId, DateTime nowUtc)
    {
        if (actorId == Guid.Empty)
        {
            return Result<AdministrativeRole>.Fail(AdministrationErrors.InvalidSelection);
        }

        var role = new AdministrativeRole(Guid.NewGuid(), actorId, nowUtc);
        var details = role.UpdateDetails(nameAr, nameEn, descriptionAr, descriptionEn, nowUtc);
        if (details.IsFailure)
        {
            return Result<AdministrativeRole>.Fail(details.Errors);
        }

        var assigned = role.ReplacePermissions(permissions, nowUtc);
        if (assigned.IsFailure)
        {
            return Result<AdministrativeRole>.Fail(assigned.Errors);
        }

        role.ModifiedOnUtc = null;
        return Result<AdministrativeRole>.Ok(role);
    }

    public static string NormalizeName(string name)
        => name.Trim().ToUpperInvariant().Normalize(NormalizationForm.FormC);

    public Result UpdateDetails(string nameAr, string nameEn, string? descriptionAr, string? descriptionEn, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(nameAr) || string.IsNullOrWhiteSpace(nameEn) ||
            nameAr.Trim().Length > 150 || nameEn.Trim().Length > 150 ||
            NormalizeName(nameAr).Length > 150 || NormalizeName(nameEn).Length > 150)
        {
            return Result.Fail(AdministrationErrors.RoleNameRequired);
        }

        if (descriptionAr?.Trim().Length > 1000 || descriptionEn?.Trim().Length > 1000)
        {
            return Result.Fail(AdministrationErrors.InvalidSelection);
        }

        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        NormalizedNameAr = NormalizeName(nameAr);
        NormalizedNameEn = NormalizeName(nameEn);
        DescriptionAr = string.IsNullOrWhiteSpace(descriptionAr) ? null : descriptionAr.Trim();
        DescriptionEn = string.IsNullOrWhiteSpace(descriptionEn) ? null : descriptionEn.Trim();
        Touch(nowUtc);
        return Result.Ok();
    }

    public Result ReplacePermissions(IReadOnlyCollection<Permission> permissions, DateTime nowUtc)
    {
        var selectedIds = permissions.Select(permission => permission.Id).ToHashSet();
        if (selectedIds.Contains(Guid.Empty) || selectedIds.Count != permissions.Count)
        {
            return Result.Fail(AdministrationErrors.InvalidSelection);
        }

        if (!permissions.Any(permission => permission.IsActive))
        {
            return Result.Fail(AdministrationErrors.PermissionRequired);
        }

        var currentIds = _permissions.Select(permission => permission.PermissionId).ToHashSet();
        var added = permissions.Where(permission => !currentIds.Contains(permission.Id)).ToArray();
        if (added.Any(permission => !permission.IsActive))
        {
            return Result.Fail(AdministrationErrors.PermissionInactive);
        }

        _permissions.RemoveAll(permission => !selectedIds.Contains(permission.PermissionId));
        foreach (var permission in added)
        {
            _permissions.Add(new AdministrativeRolePermission(Id, permission.Id, nowUtc));
        }

        Touch(nowUtc);
        return Result.Ok();
    }

    public Result Activate(DateTime nowUtc) => SetActive(true, nowUtc);

    public Result Deactivate(DateTime nowUtc) => SetActive(false, nowUtc);

    private Result SetActive(bool active, DateTime nowUtc)
    {
        if (IsActive == active)
        {
            return Result.Fail(AdministrationErrors.InvalidRoleTransition);
        }

        IsActive = active;
        Touch(nowUtc);
        return Result.Ok();
    }

    private void Touch(DateTime nowUtc)
        => ModifiedOnUtc = ModifiedOnUtc >= nowUtc ? ModifiedOnUtc.Value.AddTicks(1) : nowUtc;
}
