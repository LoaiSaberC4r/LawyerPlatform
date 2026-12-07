namespace LawyerPlatform.Domain.Administration;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711", Justification = "Permission is the RBAC domain term.")]
public sealed class AdministrativeRolePermission
{
    private AdministrativeRolePermission()
    {
    }

    internal AdministrativeRolePermission(Guid roleId, Guid permissionId, DateTime nowUtc)
    {
        AdministrativeRoleId = roleId;
        PermissionId = permissionId;
        AssignedOnUtc = nowUtc;
    }

    public Guid AdministrativeRoleId { get; private set; }
    public Guid PermissionId { get; private set; }
    public DateTime AssignedOnUtc { get; private set; }
}
