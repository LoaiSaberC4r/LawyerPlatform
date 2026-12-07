namespace LawyerPlatform.Domain.Administration;

public sealed class AdministratorRole
{
    private AdministratorRole()
    {
    }

    internal AdministratorRole(Guid profileId, Guid roleId, Guid actorId, DateTime nowUtc)
    {
        AdministratorProfileId = profileId;
        AdministrativeRoleId = roleId;
        AssignedByUserId = actorId;
        AssignedOnUtc = nowUtc;
    }

    public Guid AdministratorProfileId { get; private set; }
    public Guid AdministrativeRoleId { get; private set; }
    public Guid AssignedByUserId { get; private set; }
    public DateTime AssignedOnUtc { get; private set; }
}
