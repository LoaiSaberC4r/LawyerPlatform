using BuildingBlock.Domain.EntitiesHelper;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Accounts;

namespace LawyerPlatform.Domain.Administration;

public sealed class AdministratorProfile : AggregateRoot<Guid>
{
    private readonly List<AdministratorRole> _roles = [];

    private AdministratorProfile()
    {
    }

    private AdministratorProfile(UserAccount account, string fullName, Guid actorId, DateTime nowUtc)
        : base(Guid.NewGuid())
    {
        UserAccountId = account.Id;
        FullName = fullName.Trim();
        CreatedByUserId = actorId;
        CreatedOnUtc = nowUtc;
    }

    public Guid UserAccountId { get; private set; }
    public string FullName { get; private set; } = string.Empty;
    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedOnUtc { get; private set; }
    public DateTime? ModifiedOnUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public IReadOnlyCollection<AdministratorRole> Roles => _roles.AsReadOnly();

    public static Result<AdministratorProfile> Create(
        UserAccount account, string fullName, IReadOnlyCollection<AdministrativeRole> roles, Guid actorId, DateTime nowUtc)
    {
        if (account.Role != AccountRole.Admin || account.Id == Guid.Empty)
        {
            return Result<AdministratorProfile>.Fail(AdministrationErrors.InvalidAccountRole);
        }

        if (!IsValidName(fullName))
        {
            return Result<AdministratorProfile>.Fail(AdministrationErrors.FullNameRequired);
        }

        if (roles.Count == 0)
        {
            return Result<AdministratorProfile>.Fail(AdministrationErrors.ActiveRoleRequired);
        }

        var profile = new AdministratorProfile(account, fullName, actorId, nowUtc);
        var assigned = profile.ReplaceRoles(roles, actorId, nowUtc);
        if (assigned.IsFailure)
        {
            return Result<AdministratorProfile>.Fail(assigned.Errors);
        }

        profile.ModifiedOnUtc = null;
        return Result<AdministratorProfile>.Ok(profile);
    }

    public Result UpdateName(string fullName, DateTime nowUtc)
    {
        if (!IsValidName(fullName))
        {
            return Result.Fail(AdministrationErrors.FullNameRequired);
        }

        FullName = fullName.Trim();
        RecordModification(nowUtc);
        return Result.Ok();
    }

    public Result ReplaceRoles(IReadOnlyCollection<AdministrativeRole> roles, Guid actorId, DateTime nowUtc)
    {
        var selectedIds = roles.Select(role => role.Id).ToHashSet();
        if (actorId == Guid.Empty || selectedIds.Contains(Guid.Empty) || selectedIds.Count != roles.Count)
        {
            return Result.Fail(AdministrationErrors.InvalidSelection);
        }

        var currentIds = _roles.Select(role => role.AdministrativeRoleId).ToHashSet();
        var added = roles.Where(role => !currentIds.Contains(role.Id)).ToArray();
        if (added.Any(role => !role.IsActive))
        {
            return Result.Fail(AdministrationErrors.RoleInactive);
        }

        _roles.RemoveAll(role => !selectedIds.Contains(role.AdministrativeRoleId));
        foreach (var role in added)
        {
            _roles.Add(new AdministratorRole(Id, role.Id, actorId, nowUtc));
        }

        RecordModification(nowUtc);
        return Result.Ok();
    }

    public void RecordModification(DateTime nowUtc)
        => ModifiedOnUtc = ModifiedOnUtc >= nowUtc ? ModifiedOnUtc.Value.AddTicks(1) : nowUtc;

    private static bool IsValidName(string name)
        => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 200;
}
