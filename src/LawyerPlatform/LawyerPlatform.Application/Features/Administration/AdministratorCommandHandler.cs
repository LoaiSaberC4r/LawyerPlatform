using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Encryption;
using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.Specification;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Auth.Common;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;

namespace LawyerPlatform.Application.Features.Administration;

internal sealed class AdministratorCommandHandler(
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork,
    IReadRepository<UserAccount, LawyerPlatformReadPersistence> accounts,
    IAdministrationReader reader,
    IAdministrationPersistence persistence,
    IPasswordChallengePersistence challenges,
    IAccountIdentifierNormalizer normalizer,
    IPasswordService passwords,
    ICurrentUser currentUser,
    IDateTimeProvider clock,
    AdministrativeAuditWriter audit)
    : ICommandHandler<CreateAdministratorCommand, AdministratorDetails>,
      ICommandHandler<UpdateAdministratorCommand, bool>,
      ICommandHandler<ReplaceAdministratorRolesCommand, bool>,
      ICommandHandler<ChangeAdministratorStatusCommand, bool>,
      ICommandHandler<ResetAdministratorPasswordCommand, bool>,
      ICommandHandler<RevokeAdministratorSessionsCommand, bool>
{
    public async Task<Result<AdministratorDetails>> Handle(CreateAdministratorCommand command, CancellationToken cancellationToken)
    {
        var identity = command.Identity;
        var normalizedUserName = normalizer.NormalizeUserName(identity.UserName);
        var normalizedEmail = normalizer.NormalizeEmail(identity.Email);
        var normalizedPhone = identity.PhoneNumber.Trim();
        var error = await FindAccountConflictAsync(normalizedUserName, normalizedEmail, normalizedPhone, null, cancellationToken);
        if (error is not null)
        {
            return Result<AdministratorDetails>.Fail(error);
        }

        var hash = await HashPasswordAsync(command.InitialPassword, cancellationToken);
        if (hash.IsFailure)
        {
            return Result<AdministratorDetails>.Fail(hash.Errors);
        }

        var roles = await persistence.ReadRolesForAssignmentAsync(command.RoleIds, cancellationToken);
        if (roles.Count != command.RoleIds.Length)
        {
            return Result<AdministratorDetails>.Fail(AdministrationErrors.RoleNotFound);
        }

        var now = clock.UtcNow;
        var account = UserAccount.CreateAdmin(identity.UserName, normalizedUserName, identity.Email,
            normalizedEmail, normalizedPhone, hash.Value, now);
        if (account.IsFailure)
        {
            return Result<AdministratorDetails>.Fail(account.Errors);
        }

        var profile = AdministratorProfile.Create(account.Value, identity.FullName, roles, currentUser.UserId!.Value, now);
        if (profile.IsFailure)
        {
            return Result<AdministratorDetails>.Fail(profile.Errors);
        }

        await unitOfWork.WriteRepository<UserAccount>().AddAsync(account.Value, cancellationToken);
        await unitOfWork.WriteRepository<AdministratorProfile>().AddAsync(profile.Value, cancellationToken);
        await audit.AddAsync("Administrator.Created", "Administrator", profile.Value.Id, cancellationToken,
            newValues: new { AccountId = account.Value.Id, RoleIds = command.RoleIds.Order() });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        var result = await reader.GetAdministratorAsync(profile.Value.Id, cancellationToken);
        return Result<AdministratorDetails>.Ok(result!);
    }

    public async Task<Result<bool>> Handle(UpdateAdministratorCommand command, CancellationToken cancellationToken)
    {
        var target = await LoadTargetAsync(command.Id, command.RowVersion, cancellationToken);
        if (target.IsFailure)
        {
            return Result<bool>.Fail(target.Errors);
        }

        var (profile, account) = target.Value;
        var identity = command.Identity;
        var normalizedUserName = normalizer.NormalizeUserName(identity.UserName);
        var normalizedEmail = normalizer.NormalizeEmail(identity.Email);
        var normalizedPhone = identity.PhoneNumber.Trim();
        var error = await FindAccountConflictAsync(normalizedUserName, normalizedEmail, normalizedPhone, account.Id, cancellationToken);
        if (error is not null)
        {
            return Result<bool>.Fail(error);
        }

        var emailChanged = !string.Equals(account.Email, identity.Email.Trim(), StringComparison.Ordinal);
        var changes = new
        {
            EmailChanged = emailChanged,
            UserNameChanged = !string.Equals(account.UserName, identity.UserName.Trim(), StringComparison.Ordinal),
            PhoneNumberChanged = !string.Equals(account.PhoneNumber, normalizedPhone, StringComparison.Ordinal),
            FullNameChanged = !string.Equals(profile.FullName, identity.FullName.Trim(), StringComparison.Ordinal)
        };

        var now = clock.UtcNow;
        var updated = account.UpdateContactInformation(identity.UserName, normalizedUserName, identity.Email, normalizedEmail,
            normalizedPhone, now);
        if (updated.IsFailure)
        {
            return Result<bool>.Fail(updated.Errors);
        }

        var renamed = profile.UpdateName(identity.FullName, now);
        if (renamed.IsFailure)
        {
            return Result<bool>.Fail(renamed.Errors);
        }

        if (emailChanged)
        {
            await challenges.InvalidateOutstandingAsync(account.Id, null, now, cancellationToken);
        }

        return await SaveAsync(profile, "Administrator.Updated", cancellationToken, newValues: changes);
    }

    public async Task<Result<bool>> Handle(ReplaceAdministratorRolesCommand command, CancellationToken cancellationToken)
    {
        var profile = await unitOfWork.WriteRepository<AdministratorProfile>()
            .FirstOrDefaultAsync(new ProfileWithRoles(command.Id), cancellationToken);
        var error = CheckVersion(profile, command.RowVersion);
        if (error is not null)
        {
            return Result<bool>.Fail(error);
        }

        var accountId = profile!.UserAccountId;
        if (!await accounts.AnyAsync(account => account.Id == accountId && account.Role == AccountRole.Admin, cancellationToken))
        {
            return Result<bool>.Fail(AdministrationErrors.InvalidAccountRole);
        }

        var roles = await persistence.ReadRolesForAssignmentAsync(command.RoleIds, cancellationToken);
        if (roles.Count != command.RoleIds.Length)
        {
            return Result<bool>.Fail(AdministrationErrors.RoleNotFound);
        }

        var previous = profile.Roles.Select(assignment => assignment.AdministrativeRoleId).ToHashSet();
        var assigned = profile.ReplaceRoles(roles, currentUser.UserId!.Value, clock.UtcNow);
        if (assigned.IsFailure)
        {
            return Result<bool>.Fail(assigned.Errors);
        }

        return await SaveAsync(profile, "Administrator.RolesChanged", cancellationToken,
            new { RemovedRoleIds = previous.Except(command.RoleIds).Order() },
            new { AddedRoleIds = command.RoleIds.Except(previous).Order() });
    }

    public async Task<Result<bool>> Handle(ChangeAdministratorStatusCommand command, CancellationToken cancellationToken)
    {
        var target = await LoadTargetAsync(command.Id, command.RowVersion, cancellationToken);
        if (target.IsFailure)
        {
            return Result<bool>.Fail(target.Errors);
        }

        var (profile, account) = target.Value;
        var before = account.Status;
        var now = clock.UtcNow;
        var (change, action) = command.Operation switch
        {
            AdministratorStatusOperation.Activate => (account.Activate(now), "Administrator.Activated"),
            AdministratorStatusOperation.Deactivate => (account.Deactivate(now), "Administrator.Deactivated"),
            AdministratorStatusOperation.Suspend => (account.Suspend(now), "Administrator.Suspended"),
            AdministratorStatusOperation.Reactivate => (account.Reactivate(now), "Administrator.Reactivated"),
            _ => (Result.Fail(AccountErrors.InvalidStatusTransition), string.Empty)
        };
        if (change.IsFailure)
        {
            return Result<bool>.Fail(change.Errors);
        }

        if (account.Status != AccountStatus.Active)
        {
            await challenges.InvalidateOutstandingAsync(account.Id, null, now, cancellationToken);
        }

        profile.RecordModification(now);
        return await SaveAsync(profile, action, cancellationToken, new { Status = before.ToString() },
            new { Status = account.Status.ToString(), ReasonProvided = !string.IsNullOrWhiteSpace(command.Reason) });
    }

    public async Task<Result<bool>> Handle(ResetAdministratorPasswordCommand command, CancellationToken cancellationToken)
    {
        var target = await LoadTargetAsync(command.Id, command.RowVersion, cancellationToken);
        if (target.IsFailure)
        {
            return Result<bool>.Fail(target.Errors);
        }

        var (profile, account) = target.Value;
        if (await passwords.VerifyAsync(command.InitialPassword, account.PasswordHash, cancellationToken))
        {
            return Result<bool>.Fail(AccountErrors.PasswordMustBeDifferent);
        }

        var hash = await HashPasswordAsync(command.InitialPassword, cancellationToken);
        if (hash.IsFailure)
        {
            return Result<bool>.Fail(hash.Errors);
        }

        var now = clock.UtcNow;
        var reset = account.ResetPassword(hash.Value, now);
        if (reset.IsFailure)
        {
            return Result<bool>.Fail(reset.Errors);
        }

        await challenges.InvalidateOutstandingAsync(account.Id, null, now, cancellationToken);
        profile.RecordModification(now);
        return await SaveAsync(profile, "Administrator.PasswordReset", cancellationToken);
    }

    public async Task<Result<bool>> Handle(RevokeAdministratorSessionsCommand command, CancellationToken cancellationToken)
    {
        var target = await LoadTargetAsync(command.Id, command.RowVersion, cancellationToken);
        if (target.IsFailure)
        {
            return Result<bool>.Fail(target.Errors);
        }

        var (profile, account) = target.Value;
        var now = clock.UtcNow;
        var revoked = account.RevokeSessions(now);
        if (revoked.IsFailure)
        {
            return Result<bool>.Fail(revoked.Errors);
        }

        await challenges.InvalidateOutstandingAsync(account.Id, null, now, cancellationToken);
        profile.RecordModification(now);
        return await SaveAsync(profile, "Administrator.SessionsRevoked", cancellationToken,
            newValues: new { ReasonProvided = !string.IsNullOrWhiteSpace(command.Reason) });
    }

    private async Task<Result<(AdministratorProfile Profile, UserAccount Account)>> LoadTargetAsync(
        Guid id, string rowVersion, CancellationToken cancellationToken)
    {
        var profile = await unitOfWork.WriteRepository<AdministratorProfile>().GetByIdAsync(id, cancellationToken);
        var error = CheckVersion(profile, rowVersion);
        if (error is not null)
        {
            return Result<(AdministratorProfile, UserAccount)>.Fail(error);
        }

        var account = await challenges.LockAccountAsync(profile!.UserAccountId, cancellationToken);
        if (account is null || account.Role != AccountRole.Admin)
        {
            return Result<(AdministratorProfile, UserAccount)>.Fail(AdministrationErrors.InvalidAccountRole);
        }

        return Result<(AdministratorProfile, UserAccount)>.Ok((profile, account));
    }

    private static Error? CheckVersion(AdministratorProfile? profile, string rowVersion)
    {
        if (profile is null)
        {
            return AdministrationErrors.AdministratorNotFound;
        }

        return RowVersionCodec.TryDecode(rowVersion, out var expected) && expected.AsSpan().SequenceEqual(profile.RowVersion)
            ? null : AdministrationErrors.ConcurrencyConflict;
    }

    private async Task<Error?> FindAccountConflictAsync(string userName, string email, string phone, Guid? exceptId,
        CancellationToken cancellationToken)
    {
        var matches = await accounts.ListAsync(new ConflictingIdentity(userName, email, phone, exceptId), cancellationToken);
        if (matches.Any(account => account.UserName == userName))
        {
            return AccountErrors.UserNameAlreadyExists;
        }

        if (matches.Any(account => account.Email == email))
        {
            return AccountErrors.EmailAlreadyExists;
        }

        return matches.Any(account => account.PhoneNumber == phone) ? AccountErrors.PhoneNumberAlreadyExists : null;
    }

    private async Task<Result<string>> HashPasswordAsync(string password, CancellationToken cancellationToken)
    {
        try
        {
            return Result<string>.Ok(await passwords.HashAsync(password, cancellationToken));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return Result<string>.Fail(AuthErrors.PasswordHashingFailed);
        }
    }

    private async Task<Result<bool>> SaveAsync(AdministratorProfile profile, string action, CancellationToken cancellationToken,
        object? oldValues = null, object? newValues = null)
    {
        await audit.AddAsync(action, "Administrator", profile.Id, cancellationToken, oldValues, newValues);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }

    private sealed class ProfileWithRoles : Specification<AdministratorProfile>
    {
        public ProfileWithRoles(Guid id)
        {
            AddCriteria(profile => profile.Id == id);
            AddInclude(profile => profile.Roles);
            UseTracking();
        }
    }

    private sealed record AccountIdentity(string UserName, string Email, string PhoneNumber);

    private sealed class ConflictingIdentity : Specification<UserAccount, AccountIdentity>
    {
        public ConflictingIdentity(string userName, string email, string phone, Guid? exceptId)
        {
            AddCriteria(account => account.Id != exceptId &&
                (account.NormalizedUserName == userName || account.NormalizedEmail == email || account.PhoneNumber == phone));
            Select(account => new AccountIdentity(account.NormalizedUserName, account.NormalizedEmail, account.PhoneNumber));
        }
    }
}
