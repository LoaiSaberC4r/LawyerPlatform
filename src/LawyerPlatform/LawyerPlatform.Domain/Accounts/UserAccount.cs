using BuildingBlock.Domain.EntitiesHelper;
using BuildingBlock.Domain.Primitive;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Domain.Accounts;

public sealed class UserAccount : AggregateRoot<Guid>, IAuditableEntity
{
    private UserAccount()
    {
    }

    private UserAccount(
        Guid id,
        string userName,
        string normalizedUserName,
        string email,
        string normalizedEmail,
        string phoneNumber,
        string passwordHash,
        AccountRole role,
        bool isFirstLogin,
        DateTime nowUtc)
        : base(id)
    {
        UserName = userName.Trim();
        NormalizedUserName = normalizedUserName;
        Email = email.Trim();
        NormalizedEmail = normalizedEmail;
        PhoneNumber = phoneNumber.Trim();
        PasswordHash = passwordHash;
        Role = role;
        Status = AccountStatus.Active;
        IsFirstLogin = isFirstLogin;
        PasswordChangedOnUtc = nowUtc;
        CredentialVersion = 1;
    }

    public string UserName { get; private set; } = string.Empty;
    public string NormalizedUserName { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string NormalizedEmail { get; private set; } = string.Empty;
    public string PhoneNumber { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public AccountRole Role { get; private set; }
    public AccountStatus Status { get; private set; }
    public DeactivationSource? DeactivatedBy { get; private set; }
    public DateTime? DeactivatedOnUtc { get; private set; }
    public bool IsFirstLogin { get; private set; }
    public DateTime PasswordChangedOnUtc { get; private set; }
    public DateTime? LastLoginOnUtc { get; private set; }
    public int CredentialVersion { get; private set; }
    public DateTime CreatedOnUtc { get; set; }
    public DateTime? ModifiedOnUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];

    public static Result<UserAccount> CreateSuperAdmin(
        Guid id,
        string userName,
        string normalizedUserName,
        string email,
        string normalizedEmail,
        string phoneNumber,
        string passwordHash,
        DateTime nowUtc)
        => Create(id, userName, normalizedUserName, email, normalizedEmail, phoneNumber, passwordHash, AccountRole.SuperAdmin, true, nowUtc);

    public static Result<UserAccount> CreateLawyer(
        string userName,
        string normalizedUserName,
        string email,
        string normalizedEmail,
        string phoneNumber,
        string passwordHash,
        DateTime nowUtc)
        => Create(Guid.NewGuid(), userName, normalizedUserName, email, normalizedEmail, phoneNumber, passwordHash, AccountRole.Lawyer, false, nowUtc);

    public static Result<UserAccount> CreateClient(
        string userName,
        string normalizedUserName,
        string email,
        string normalizedEmail,
        string phoneNumber,
        string passwordHash,
        DateTime nowUtc)
        => Create(Guid.NewGuid(), userName, normalizedUserName, email, normalizedEmail, phoneNumber, passwordHash, AccountRole.Client, false, nowUtc);

    public static Result<UserAccount> CreateAdmin(
        string userName, string normalizedUserName, string email, string normalizedEmail,
        string phoneNumber, string passwordHash, DateTime nowUtc)
        => Create(Guid.NewGuid(), userName, normalizedUserName, email, normalizedEmail, phoneNumber,
            passwordHash, AccountRole.Admin, true, nowUtc);

    public Result ResetPassword(string passwordHash, DateTime nowUtc)
    {
        if (Role != AccountRole.Admin)
        {
            return Result.Fail(Administration.AdministrationErrors.InvalidAccountRole);
        }

        var result = ChangePassword(passwordHash, nowUtc);
        if (result.IsSuccess)
        {
            IsFirstLogin = true;
        }

        return result;
    }

    public Result RevokeSessions(DateTime nowUtc)
    {
        if (CredentialVersion == int.MaxValue)
        {
            return Result.Fail(AccountErrors.CredentialVersionLimitReached);
        }

        CredentialVersion++;
        ModifiedOnUtc = nowUtc;
        return Result.Ok();
    }

    public Result UpdateContactInformation(string userName, string normalizedUserName,
        string email, string normalizedEmail, string phoneNumber, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(normalizedUserName))
        {
            return Result.Fail(AccountErrors.UserNameRequired);
        }

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return Result.Fail(AccountErrors.EmailRequired);
        }

        if (string.IsNullOrWhiteSpace(phoneNumber))
        {
            return Result.Fail(AccountErrors.PhoneNumberRequired);
        }

        if ((Role == AccountRole.Admin || Status == AccountStatus.Inactive) && !string.Equals(Email, email.Trim(), StringComparison.Ordinal))
        {
            var revoke = RevokeSessions(nowUtc);
            if (revoke.IsFailure)
            {
                return revoke;
            }
        }

        UserName = userName.Trim();
        NormalizedUserName = normalizedUserName;
        Email = email.Trim();
        NormalizedEmail = normalizedEmail;
        PhoneNumber = phoneNumber.Trim();
        ModifiedOnUtc = nowUtc;
        return Result.Ok();
    }

    public Result Activate(DateTime nowUtc)
    {
        if (Role != AccountRole.Admin || Status != AccountStatus.Inactive)
        {
            return Result.Fail(AccountErrors.InvalidStatusTransition);
        }

        Status = AccountStatus.Active;
        ClearDeactivation();
        ModifiedOnUtc = nowUtc;
        return Result.Ok();
    }

    public void RecordSuccessfulLogin(DateTime nowUtc)
        => LastLoginOnUtc = nowUtc;

    public Result ChangePassword(string passwordHash, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            return Result.Fail(AccountErrors.PasswordHashRequired);
        }

        var revoke = RevokeSessions(nowUtc);
        if (revoke.IsFailure)
        {
            return revoke;
        }

        PasswordHash = passwordHash;
        PasswordChangedOnUtc = nowUtc;
        IsFirstLogin = false;
        return Result.Ok();
    }

    public Result Suspend(DateTime nowUtc)
    {
        if (Status != AccountStatus.Active)
        {
            return Result.Fail(AccountErrors.InvalidStatusTransition);
        }

        var revoke = RevokeSessions(nowUtc);
        if (revoke.IsFailure)
        {
            return revoke;
        }

        Status = AccountStatus.Suspended;
        ModifiedOnUtc = nowUtc;
        return Result.Ok();
    }

    public Result Reactivate(DateTime nowUtc)
    {
        if (Status != AccountStatus.Suspended)
        {
            return Result.Fail(AccountErrors.InvalidStatusTransition);
        }

        // Legacy owner suspensions may not have retired the preceding active session.
        if (AccountLifecyclePolicy.IsOwnerRole(Role))
        {
            var revoke = RevokeSessions(nowUtc);
            if (revoke.IsFailure) return revoke;
        }

        Status = AccountStatus.Active;
        ModifiedOnUtc = nowUtc;
        return Result.Ok();
    }

    public Result Deactivate(DateTime nowUtc, DeactivationSource source = DeactivationSource.Administration)
    {
        if (Status != AccountStatus.Active || !Enum.IsDefined(source) ||
            source == DeactivationSource.Self && !AccountLifecyclePolicy.IsOwnerRole(Role))
            return Result.Fail(AccountErrors.InvalidStatusTransition);

        var revoke = RevokeSessions(nowUtc);
        if (revoke.IsFailure) return revoke;

        Status = AccountStatus.Inactive;
        DeactivatedBy = source;
        DeactivatedOnUtc = nowUtc;
        return Result.Ok();
    }

    public Result ReactivateInactive(DateTime nowUtc, bool self)
    {
        if (!AccountLifecyclePolicy.IsOwnerRole(Role) || Status != AccountStatus.Inactive)
            return Result.Fail(AccountErrors.InvalidStatusTransition);
        if (self && !AccountLifecyclePolicy.CanSelfReactivate(Status, DeactivatedBy))
            return Result.Fail(AccountErrors.SelfReactivationNotAllowed);

        var revoke = RevokeSessions(nowUtc);
        if (revoke.IsFailure) return revoke;

        Status = AccountStatus.Active;
        ClearDeactivation();
        return Result.Ok();
    }

    private void ClearDeactivation()
    {
        DeactivatedBy = null;
        DeactivatedOnUtc = null;
    }

    private static Result<UserAccount> Create(
        Guid id,
        string userName,
        string normalizedUserName,
        string email,
        string normalizedEmail,
        string phoneNumber,
        string passwordHash,
        AccountRole role,
        bool isFirstLogin,
        DateTime nowUtc)
    {
        var errors = new List<Error>();
        if (id == Guid.Empty)
        {
            errors.Add(Error.Validation("Account.IdRequired", ErrorMessage.AccountIdRequired));
        }

        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(normalizedUserName))
        {
            errors.Add(AccountErrors.UserNameRequired);
        }

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(normalizedEmail))
        {
            errors.Add(AccountErrors.EmailRequired);
        }

        if (string.IsNullOrWhiteSpace(phoneNumber))
        {
            errors.Add(AccountErrors.PhoneNumberRequired);
        }

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            errors.Add(AccountErrors.PasswordHashRequired);
        }

        return errors.Count > 0
            ? Result<UserAccount>.Fail(errors)
            : Result<UserAccount>.Ok(new UserAccount(id, userName, normalizedUserName, email, normalizedEmail, phoneNumber, passwordHash, role, isFirstLogin, nowUtc));
    }
}
