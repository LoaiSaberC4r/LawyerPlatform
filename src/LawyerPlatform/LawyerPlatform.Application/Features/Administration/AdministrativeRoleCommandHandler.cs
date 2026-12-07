using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.Specification;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Administration;

namespace LawyerPlatform.Application.Features.Administration;

internal sealed class AdministrativeRoleCommandHandler(
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork,
    IReadRepository<AdministrativeRole, LawyerPlatformReadPersistence> roleReader,
    IAdministrationReader reader,
    IAdministrationPersistence persistence,
    ICurrentUser currentUser,
    IDateTimeProvider clock,
    AdministrativeAuditWriter audit)
    : ICommandHandler<CreateAdministrativeRoleCommand, AdministrativeRoleDetails>,
      ICommandHandler<UpdateAdministrativeRoleCommand, bool>,
      ICommandHandler<ReplaceAdministrativeRolePermissionsCommand, bool>,
      ICommandHandler<ChangeAdministrativeRoleStatusCommand, bool>
{
    public async Task<Result<AdministrativeRoleDetails>> Handle(CreateAdministrativeRoleCommand command, CancellationToken cancellationToken)
    {
        var identity = command.Identity;
        var conflict = await FindConflictAsync(identity, null, cancellationToken);
        if (conflict is not null)
        {
            return Result<AdministrativeRoleDetails>.Fail(conflict);
        }

        var selection = await LoadPermissionsAsync(command.PermissionIds, [], cancellationToken);
        if (selection.IsFailure)
        {
            return Result<AdministrativeRoleDetails>.Fail(selection.Errors);
        }

        var role = AdministrativeRole.Create(identity.NameAr, identity.NameEn, identity.DescriptionAr, identity.DescriptionEn,
            selection.Value, currentUser.UserId!.Value, clock.UtcNow);
        if (role.IsFailure)
        {
            return Result<AdministrativeRoleDetails>.Fail(role.Errors);
        }

        await unitOfWork.WriteRepository<AdministrativeRole>().AddAsync(role.Value, cancellationToken);
        await audit.AddAsync("AdministrativeRole.Created", "AdministrativeRole", role.Value.Id, cancellationToken,
            newValues: new { Permissions = selection.Value.Select(permission => permission.Code).Order(StringComparer.Ordinal) });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<AdministrativeRoleDetails>.Ok((await reader.GetRoleAsync(role.Value.Id, cancellationToken))!);
    }

    public async Task<Result<bool>> Handle(UpdateAdministrativeRoleCommand command, CancellationToken cancellationToken)
    {
        var target = await LoadRoleAsync(command.Id, command.RowVersion, cancellationToken);
        if (target.IsFailure)
        {
            return Result<bool>.Fail(target.Errors);
        }

        var identity = command.Identity;
        var conflict = await FindConflictAsync(identity, command.Id, cancellationToken);
        if (conflict is not null)
        {
            return Result<bool>.Fail(conflict);
        }

        var role = target.Value;
        var changes = new
        {
            NameArChanged = !string.Equals(role.NameAr, identity.NameAr.Trim(), StringComparison.Ordinal),
            NameEnChanged = !string.Equals(role.NameEn, identity.NameEn.Trim(), StringComparison.Ordinal),
            DescriptionArChanged = !string.Equals(role.DescriptionAr ?? "", identity.DescriptionAr?.Trim() ?? "", StringComparison.Ordinal),
            DescriptionEnChanged = !string.Equals(role.DescriptionEn ?? "", identity.DescriptionEn?.Trim() ?? "", StringComparison.Ordinal)
        };
        var updated = role.UpdateDetails(identity.NameAr, identity.NameEn, identity.DescriptionAr, identity.DescriptionEn, clock.UtcNow);
        return updated.IsFailure ? Result<bool>.Fail(updated.Errors) :
            await SaveAsync(role, "AdministrativeRole.Updated", cancellationToken, newValues: changes);
    }

    public async Task<Result<bool>> Handle(ReplaceAdministrativeRolePermissionsCommand command, CancellationToken cancellationToken)
    {
        var target = await LoadRoleAsync(command.Id, command.RowVersion, cancellationToken);
        if (target.IsFailure)
        {
            return Result<bool>.Fail(target.Errors);
        }

        var role = target.Value;
        var previous = role.Permissions.Select(permission => permission.PermissionId).ToArray();
        var selection = await LoadPermissionsAsync(command.PermissionIds, previous, cancellationToken);
        if (selection.IsFailure)
        {
            return Result<bool>.Fail(selection.Errors);
        }

        var replaced = role.ReplacePermissions(selection.Value, clock.UtcNow);
        if (replaced.IsFailure)
        {
            return Result<bool>.Fail(replaced.Errors);
        }

        var removed = await persistence.ReadPermissionCodesAsync(previous.Except(command.PermissionIds).ToArray(), cancellationToken);
        var added = selection.Value.Where(permission => !previous.Contains(permission.Id))
            .Select(permission => permission.Code).Order(StringComparer.Ordinal);
        return await SaveAsync(role, "AdministrativeRole.PermissionsChanged", cancellationToken,
            new { RemovedPermissions = removed }, new { AddedPermissions = added });
    }

    public async Task<Result<bool>> Handle(ChangeAdministrativeRoleStatusCommand command, CancellationToken cancellationToken)
    {
        var target = await LoadRoleAsync(command.Id, command.RowVersion, cancellationToken);
        if (target.IsFailure)
        {
            return Result<bool>.Fail(target.Errors);
        }

        var role = target.Value;
        var changed = command.Activate ? role.Activate(clock.UtcNow) : role.Deactivate(clock.UtcNow);
        if (changed.IsFailure)
        {
            return Result<bool>.Fail(changed.Errors);
        }

        return await SaveAsync(role, command.Activate ? "AdministrativeRole.Activated" : "AdministrativeRole.Deactivated",
            cancellationToken, new { IsActive = !command.Activate }, new { IsActive = command.Activate });
    }

    private async Task<Result<IReadOnlyList<Permission>>> LoadPermissionsAsync(Guid[] selected, Guid[] retained,
        CancellationToken cancellationToken)
    {
        var permissions = await persistence.ReadPermissionsForAssignmentAsync(selected, cancellationToken);
        if (permissions.Count != selected.Length)
        {
            return Result<IReadOnlyList<Permission>>.Fail(AdministrationErrors.PermissionNotFound);
        }

        if (permissions.Any(permission => !retained.Contains(permission.Id) &&
            (!permission.IsActive || !PermissionCatalog.IsSupported(permission.Code))))
        {
            return Result<IReadOnlyList<Permission>>.Fail(AdministrationErrors.PermissionInactive);
        }

        return permissions.Any(permission => permission.IsActive && PermissionCatalog.IsSupported(permission.Code))
            ? Result<IReadOnlyList<Permission>>.Ok(permissions)
            : Result<IReadOnlyList<Permission>>.Fail(AdministrationErrors.PermissionRequired);
    }

    private async Task<Result<AdministrativeRole>> LoadRoleAsync(Guid id, string rowVersion, CancellationToken cancellationToken)
    {
        var role = await unitOfWork.WriteRepository<AdministrativeRole>()
            .FirstOrDefaultAsync(new RoleWithPermissions(id), cancellationToken);
        if (role is null)
        {
            return Result<AdministrativeRole>.Fail(AdministrationErrors.RoleNotFound);
        }

        return RowVersionCodec.TryDecode(rowVersion, out var expected) && expected.AsSpan().SequenceEqual(role.RowVersion)
            ? Result<AdministrativeRole>.Ok(role) : Result<AdministrativeRole>.Fail(AdministrationErrors.ConcurrencyConflict);
    }

    private async Task<Error?> FindConflictAsync(AdministrativeRoleIdentity identity, Guid? exceptId, CancellationToken cancellationToken)
    {
        var ar = AdministrativeRole.NormalizeName(identity.NameAr);
        var en = AdministrativeRole.NormalizeName(identity.NameEn);
        var matches = await roleReader.ListAsync(new ConflictingRoleNames(ar, en, exceptId), cancellationToken);
        if (matches.Any(match => match.NameAr == ar))
        {
            return AdministrationErrors.DuplicateNameAr;
        }

        return matches.Count > 0 ? AdministrationErrors.DuplicateNameEn : null;
    }

    private async Task<Result<bool>> SaveAsync(AdministrativeRole role, string action, CancellationToken cancellationToken,
        object? oldValues = null, object? newValues = null)
    {
        await audit.AddAsync(action, "AdministrativeRole", role.Id, cancellationToken, oldValues, newValues);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }

    private sealed class RoleWithPermissions : Specification<AdministrativeRole>
    {
        public RoleWithPermissions(Guid id)
        {
            AddCriteria(role => role.Id == id);
            AddInclude(role => role.Permissions);
            UseTracking();
        }
    }

    private sealed record RoleNames(string NameAr, string NameEn);

    private sealed class ConflictingRoleNames : Specification<AdministrativeRole, RoleNames>
    {
        public ConflictingRoleNames(string ar, string en, Guid? exceptId)
        {
            AddCriteria(role => role.Id != exceptId && (role.NormalizedNameAr == ar || role.NormalizedNameEn == en));
            Select(role => new RoleNames(role.NormalizedNameAr, role.NormalizedNameEn));
        }
    }
}
