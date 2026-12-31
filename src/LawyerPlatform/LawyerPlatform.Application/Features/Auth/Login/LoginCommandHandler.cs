using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Encryption;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Auth.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;

namespace LawyerPlatform.Application.Features.Auth.Login;

internal sealed class LoginCommandHandler(
    IReadRepository<UserAccount, LawyerPlatformReadPersistence> accountReader,
    IPasswordService passwordService,
    IAccountIdentifierNormalizer normalizer,
    IPasswordLifecycleService passwordLifecycleService,
    IJwtProvider jwtProvider,
    IUserAuthenticationStateReader authentication,
    IReadRepository<AdministratorProfile, LawyerPlatformReadPersistence> profileReader,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork,
    IDateTimeProvider clock,
    AdministrativeAuditWriter audit)
    : ICommandHandler<LoginCommand, AuthTokenResponse>
{
    public async Task<Result<AuthTokenResponse>> Handle(LoginCommand command, CancellationToken cancellationToken)
    {
        var identifier = command.UserNameOrEmail.Trim();
        var account = identifier.Contains('@', StringComparison.Ordinal)
            ? await accountReader.FirstOrDefaultAsync(
                new GetUserAccountByNormalizedEmailForLoginSpec(normalizer.NormalizeEmail(identifier)),
                cancellationToken)
            : await accountReader.FirstOrDefaultAsync(
                new GetUserAccountByNormalizedUserNameForLoginSpec(normalizer.NormalizeUserName(identifier)),
                cancellationToken);

        if (account is null || !await passwordService.VerifyAsync(command.Password, account.PasswordHash, cancellationToken))
        {
            return Result<AuthTokenResponse>.Fail(AuthErrors.InvalidCredentials);
        }

        // Older professional suspensions predate account-level suspension.
        if (account.Role == AccountRole.Lawyer &&
            (await authentication.ReadAsync(account.Id, cancellationToken))?.Status == AccountStatus.Suspended)
            return Result<AuthTokenResponse>.Fail(AccountErrors.Suspended);

        if (account.Status == AccountStatus.Inactive && AccountLifecyclePolicy.IsOwnerRole(account.Role))
        {
            var security = passwordLifecycleService.Evaluate(account);
            if (security.PasswordChangeRequired)
                return Result<AuthTokenResponse>.Fail(AccountErrors.PasswordChangeRequired);

            var limited = jwtProvider.GenerateManagementToken(account, security);
            return Result<AuthTokenResponse>.Ok(AuthResponseFactory.Create(account, security, limited) with
            {
                AccessToken = null,
                SessionType = LawyerPlatformClaimTypes.Management,
                ManagementToken = limited.AccessToken,
                AccountStatus = nameof(AccountStatus.Inactive)
            });
        }

        var activeResult = AccountStatusGuard.EnsureActive(account);
        if (activeResult.IsFailure)
        {
            return Result<AuthTokenResponse>.Fail(activeResult.Errors);
        }

        if (account.Role == AccountRole.Admin)
        {
            var profile = await profileReader.GetByPropertyAsync(item => item.UserAccountId == account.Id, cancellationToken);
            var tracked = await unitOfWork.WriteRepository<UserAccount>().GetByIdAsync(account.Id, cancellationToken);
            if (profile is null || tracked is null || tracked.Role != AccountRole.Admin ||
                tracked.Status != AccountStatus.Active || tracked.CredentialVersion != account.CredentialVersion)
            {
                return Result<AuthTokenResponse>.Fail(AuthErrors.InvalidCredentials);
            }

            tracked.RecordSuccessfulLogin(clock.UtcNow);
            await audit.AddAsync(tracked.Id, AccountRole.Admin, "Administrator.LoginSucceeded",
                "Administrator", profile.Id, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            account = tracked;
        }

        var lifecycle = passwordLifecycleService.Evaluate(account);
        var token = jwtProvider.GenerateToken(account, lifecycle);
        return Result<AuthTokenResponse>.Ok(AuthResponseFactory.Create(account, lifecycle, token));
    }
}
