using System.Globalization;
using BuildingBlock.Application.Abstraction.Encryption;
using BuildingBlock.Application.Email;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.Specification;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Auth.Common;
using LawyerPlatform.Application.Features.Auth.ForgotPassword.RequestOtp;
using LawyerPlatform.Application.Notifications.Email;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Accounts;
using Microsoft.Extensions.Logging;

namespace LawyerPlatform.Application.Features.Auth.PasswordChallenges;

internal sealed partial class PasswordChallengeService(
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork,
    IPasswordChallengePersistence persistence,
    IPasswordResetSecretGenerator secrets,
    IPasswordResetTokenHasher hasher,
    IPasswordResetPolicy policy,
    IPasswordService passwords,
    IDateTimeProvider clock,
    IPasswordResetOtpEmailFactory emailFactory,
    IEmailSender emailSender,
    AdministrativeAuditWriter audit,
    ILogger<PasswordChallengeService> logger)
{
    public async Task<Result<RequestPasswordResetOtpResponse>> RequestAsync(
        Guid? accountId, PasswordChallengePurpose purpose, int? sessionVersion, string? currentPassword,
        CancellationToken cancellationToken, string? recoveryEmail = null)
    {
        var requestId = Guid.NewGuid();
        var response = new RequestPasswordResetOtpResponse(requestId, checked(policy.OtpExpirationMinutes * 60),
            policy.ResendCooldownSeconds);
        if (purpose == PasswordChallengePurpose.AccountDeletion) return Result<RequestPasswordResetOtpResponse>.Fail(AccountErrors.InvalidSession);
        if (accountId is null)
        {
            return Result<RequestPasswordResetOtpResponse>.Ok(response);
        }

        EmailMessage message;
        await using (var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken))
        {
            var account = await persistence.LockAccountAsync(accountId.Value, cancellationToken);
            if (account is null || !PasswordResetChallenge.IsEligible(account, purpose) ||
                (purpose == PasswordChallengePurpose.ForgotPassword &&
                 !string.Equals(account.NormalizedEmail, recoveryEmail, StringComparison.Ordinal)) ||
                (purpose == PasswordChallengePurpose.ChangePassword && !IsCurrentAdmin(account, sessionVersion)))
            {
                return purpose == PasswordChallengePurpose.ForgotPassword
                    ? Result<RequestPasswordResetOtpResponse>.Ok(response)
                    : Result<RequestPasswordResetOtpResponse>.Fail(AuthErrors.Unauthenticated);
            }

            if (purpose == PasswordChallengePurpose.ChangePassword &&
                !await passwords.VerifyAsync(currentPassword!, account.PasswordHash, cancellationToken))
            {
                return Result<RequestPasswordResetOtpResponse>.Fail(AccountErrors.CurrentPasswordInvalid);
            }

            var staged = await StageAsync(account, purpose, requestId, cancellationToken);
            if (staged.IsFailure)
                return purpose == PasswordChallengePurpose.ForgotPassword && staged.Errors[0].Type == ErrorType.RateLimit
                    ? Result<RequestPasswordResetOtpResponse>.Ok(response)
                    : Result<RequestPasswordResetOtpResponse>.Fail(staged.Errors);

            message = staged.Value;
            await transaction.CommitAsync(cancellationToken);
        }

        await DeliverAsync(message, cancellationToken);
        return Result<RequestPasswordResetOtpResponse>.Ok(response);
    }

    // The caller locks the account and commits before delivery. No OTP goes through the persistent outbox.
    internal async Task<Result<EmailMessage>> StageAsync(UserAccount account, PasswordChallengePurpose purpose,
        Guid requestId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var repository = unitOfWork.WriteRepository<PasswordResetChallenge>();
        var latest = await repository.FirstOrDefaultAsync(new LatestChallenge(account.Id, purpose), cancellationToken);
        if (latest is not null && (latest.CredentialVersionAtCreation == account.CredentialVersion ||
            purpose == PasswordChallengePurpose.AccountDeletion))
        {
            var resendOn = latest.CreatedOnUtc.AddSeconds(policy.ResendCooldownSeconds);
            if (resendOn > now)
                return Result<EmailMessage>.Fail(purpose == PasswordChallengePurpose.AccountDeletion
                    ? AccountErrors.DeletionResendTooSoon(resendOn - now)
                    : PasswordResetErrors.RateLimitExceeded(resendOn - now));
        }

        if (latest is { IsInvalidated: false, IsConsumed: false })
        {
            latest.Invalidate(now);
            // Release the filtered unique index entry before inserting its replacement.
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        var otp = secrets.GenerateOtp();
        var challenge = PasswordResetChallenge.Create(requestId, account.Id,
            hasher.HashOtp(BindSecret(otp, requestId, account.Id, purpose, account.CredentialVersion)),
            now, now.AddMinutes(policy.OtpExpirationMinutes), purpose, account.CredentialVersion);
        if (challenge.IsFailure) return Result<EmailMessage>.Fail(challenge.Errors);

        await repository.AddAsync(challenge.Value, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<EmailMessage>.Ok(emailFactory.Create(account.Email, otp, policy.OtpExpirationMinutes, purpose));
    }

    internal async Task DeliverAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await emailSender.SendAsync(message, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            DeliveryFailed(logger);
        }
    }

    internal async Task<Result> VerifyDeletionAsync(UserAccount account, Guid id, string otp, CancellationToken ct)
    {
        var challenge = await unitOfWork.WriteRepository<PasswordResetChallenge>().GetByIdAsync(id, ct);
        var now = clock.UtcNow;
        if (challenge is null || !challenge.Matches(account, PasswordChallengePurpose.AccountDeletion))
            return Result.Fail(AccountErrors.DeletionChallengeInvalid);
        if (challenge.FailedAttemptCount >= policy.MaximumVerificationAttempts)
            return Result.Fail(AccountErrors.DeletionOtpExhausted);
        if (challenge.IsExpired(now)) return Result.Fail(AccountErrors.DeletionOtpExpired);
        if (!challenge.CanVerify(now, policy.MaximumVerificationAttempts))
            return Result.Fail(AccountErrors.DeletionChallengeInvalid);

        if (hasher.VerifyOtp(BindSecret(otp, challenge), challenge.OtpHash))
            return Result.Ok(); // The deletion transaction removes every challenge for this account.

        challenge.RegisterFailedAttempt(now, policy.MaximumVerificationAttempts);
        await unitOfWork.SaveChangesAsync(ct);
        return Result.Fail(challenge.IsInvalidated ? AccountErrors.DeletionOtpExhausted : AccountErrors.DeletionOtpInvalid);
    }

    public async Task<Result<(string Token, int ExpiresInSeconds)>> VerifyAsync(
        Guid requestId, string otp, PasswordChallengePurpose purpose, UserAuthenticationState? actor, CancellationToken cancellationToken)
    {
        var challenge = await unitOfWork.WriteRepository<PasswordResetChallenge>().GetByIdAsync(requestId, cancellationToken);
        var now = clock.UtcNow;
        if (purpose == PasswordChallengePurpose.AccountDeletion || challenge is null || challenge.Purpose != purpose ||
            (actor is not null && challenge.UserAccountId != actor.UserAccountId) ||
            !challenge.CanVerify(now, policy.MaximumVerificationAttempts))
        {
            return OtpFailure();
        }

        var account = await unitOfWork.WriteRepository<UserAccount>().GetByIdAsync(challenge.UserAccountId, cancellationToken);
        if (account is null || !challenge.Matches(account, purpose) ||
            (purpose == PasswordChallengePurpose.ChangePassword && !IsCurrentAdmin(account, actor?.CredentialVersion)))
        {
            return OtpFailure();
        }

        if (!hasher.VerifyOtp(BindSecret(otp, challenge), challenge.OtpHash))
        {
            var attempted = challenge.RegisterFailedAttempt(now, policy.MaximumVerificationAttempts);
            if (attempted.IsSuccess)
            {
                // This command intentionally has no transaction marker. A failed OTP response commits its counter.
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return OtpFailure();
        }

        var verified = challenge.Verify(now, policy.MaximumVerificationAttempts);
        if (verified.IsFailure)
        {
            return OtpFailure();
        }

        var token = secrets.GenerateResetToken();
        var issued = challenge.IssueResetToken(hasher.HashResetToken(BindSecret(token, challenge)),
            now.AddMinutes(policy.ResetTokenExpirationMinutes), now);
        if (issued.IsFailure)
        {
            return OtpFailure();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<(string, int)>.Ok((token, checked(policy.ResetTokenExpirationMinutes * 60)));
    }

    public async Task<Result> CompleteAsync(Guid requestId, string token, string newPassword,
        PasswordChallengePurpose purpose, UserAuthenticationState? actor, CancellationToken cancellationToken)
    {
        var challenge = await unitOfWork.WriteRepository<PasswordResetChallenge>().GetByIdAsync(requestId, cancellationToken);
        var now = clock.UtcNow;
        if (purpose == PasswordChallengePurpose.AccountDeletion || challenge is null || challenge.Purpose != purpose ||
            (actor is not null && challenge.UserAccountId != actor.UserAccountId) || !challenge.CanReset(now) ||
            !hasher.VerifyResetToken(BindSecret(token, challenge), challenge.ResetTokenHash!))
        {
            return Result.Fail(PasswordResetErrors.ResetTokenInvalidOrExpired);
        }

        var account = await persistence.LockAccountAsync(challenge.UserAccountId, cancellationToken);
        if (account is null || !challenge.Matches(account, purpose) ||
            (purpose == PasswordChallengePurpose.ChangePassword && !IsCurrentAdmin(account, actor?.CredentialVersion)))
        {
            return Result.Fail(PasswordResetErrors.ResetTokenInvalidOrExpired);
        }

        if (!passwords.IsStrongPassword(newPassword))
        {
            return Result.Fail(AccountErrors.NewPasswordInvalid);
        }

        if (await passwords.VerifyAsync(newPassword, account.PasswordHash, cancellationToken))
        {
            return Result.Fail(PasswordResetErrors.PasswordMustBeDifferent);
        }

        string hash;
        try
        {
            hash = await passwords.HashAsync(newPassword, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return Result.Fail(AuthErrors.PasswordHashingFailed);
        }

        now = clock.UtcNow;
        var consumed = challenge.Consume(now);
        if (consumed.IsFailure)
        {
            return Result.Fail(PasswordResetErrors.ResetTokenInvalidOrExpired);
        }

        var changed = account.ChangePassword(hash, now);
        if (changed.IsFailure)
        {
            return changed;
        }

        await persistence.InvalidateOutstandingAsync(account.Id, challenge.Id, now, cancellationToken);
        if (account.Role == AccountRole.Admin)
        {
            var action = purpose == PasswordChallengePurpose.ChangePassword ? "Administrator.PasswordChanged" : "Administrator.PasswordRecovered";
            await audit.AddAsync(account.Id, AccountRole.Admin, action, "UserAccount", account.Id, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }

    private Result<(string, int)> OtpFailure()
    {
        VerificationFailed(logger);
        return Result<(string, int)>.Fail(PasswordResetErrors.OtpInvalidOrExpired);
    }

    private static bool IsCurrentAdmin(UserAccount account, int? version)
        => account.Role == AccountRole.Admin && account.CredentialVersion == version;

    private static string BindSecret(string secret, PasswordResetChallenge challenge)
        => BindSecret(secret, challenge.Id, challenge.UserAccountId, challenge.Purpose, challenge.CredentialVersionAtCreation);

    private static string BindSecret(string secret, Guid id, Guid userId, PasswordChallengePurpose purpose, int version)
        => string.Create(CultureInfo.InvariantCulture, $"{id:N}:{userId:N}:{(int)purpose}:{version}:{secret}");

    private sealed class LatestChallenge : Specification<PasswordResetChallenge>
    {
        public LatestChallenge(Guid id, PasswordChallengePurpose purpose)
        {
            AddCriteria(challenge => challenge.UserAccountId == id && challenge.Purpose == purpose);
            AddOrderByDescending(challenge => challenge.CreatedOnUtc);
            AddOrderByDescending(challenge => challenge.Id);
            UseTracking();
        }
    }

    [LoggerMessage(EventId = 4401, Level = LogLevel.Warning, Message = "OTP delivery failed.")]
    private static partial void DeliveryFailed(ILogger logger);

    [LoggerMessage(EventId = 4402, Level = LogLevel.Information, Message = "Password OTP verification failed.")]
    private static partial void VerificationFailed(ILogger logger);
}
