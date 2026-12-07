using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Auth.ForgotPassword.RequestOtp;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Application.Features.Auth.PasswordChallenges;

public sealed record RequestAdminPasswordOtpCommand(string CurrentPassword) : ICommand<RequestPasswordResetOtpResponse>;
public sealed record VerifyAdminPasswordOtpCommand(Guid RequestId, string Otp) : ICommand<VerifyAdminPasswordOtpResponse>;
public sealed record ConfirmAdminPasswordChangeCommand(Guid RequestId, string ChangeToken, string NewPassword, string ConfirmPassword)
    : ICommand<ConfirmAdminPasswordChangeResponse>, ITransactionalCommand<LawyerPlatformWritePersistence>;

public sealed record VerifyAdminPasswordOtpResponse(string ChangeToken, int ExpiresInSeconds);
public sealed record ConfirmAdminPasswordChangeResponse(bool PasswordChanged, bool RequiresLogin);

internal sealed class AdminPasswordChallengeHandler(AdministrativeAuthorization authorization, PasswordChallengeService challenges)
    : ICommandHandler<RequestAdminPasswordOtpCommand, RequestPasswordResetOtpResponse>,
      ICommandHandler<VerifyAdminPasswordOtpCommand, VerifyAdminPasswordOtpResponse>,
      ICommandHandler<ConfirmAdminPasswordChangeCommand, ConfirmAdminPasswordChangeResponse>
{
    public async Task<Result<RequestPasswordResetOtpResponse>> Handle(
        RequestAdminPasswordOtpCommand command, CancellationToken cancellationToken)
    {
        var actor = await GetAdminAsync(cancellationToken);
        return actor.IsFailure ? Result<RequestPasswordResetOtpResponse>.Fail(actor.Errors) :
            await challenges.RequestAsync(actor.Value.UserAccountId, PasswordChallengePurpose.ChangePassword,
                actor.Value.CredentialVersion, command.CurrentPassword, cancellationToken);
    }

    public async Task<Result<VerifyAdminPasswordOtpResponse>> Handle(
        VerifyAdminPasswordOtpCommand command, CancellationToken cancellationToken)
    {
        var actor = await GetAdminAsync(cancellationToken);
        if (actor.IsFailure)
        {
            return Result<VerifyAdminPasswordOtpResponse>.Fail(actor.Errors);
        }

        var verified = await challenges.VerifyAsync(command.RequestId, command.Otp,
            PasswordChallengePurpose.ChangePassword, actor.Value, cancellationToken);
        return verified.IsSuccess
            ? Result<VerifyAdminPasswordOtpResponse>.Ok(new(verified.Value.Token, verified.Value.ExpiresInSeconds))
            : Result<VerifyAdminPasswordOtpResponse>.Fail(verified.Errors);
    }

    public async Task<Result<ConfirmAdminPasswordChangeResponse>> Handle(
        ConfirmAdminPasswordChangeCommand command, CancellationToken cancellationToken)
    {
        var actor = await GetAdminAsync(cancellationToken);
        if (actor.IsFailure)
        {
            return Result<ConfirmAdminPasswordChangeResponse>.Fail(actor.Errors);
        }

        var changed = await challenges.CompleteAsync(command.RequestId, command.ChangeToken, command.NewPassword,
            PasswordChallengePurpose.ChangePassword, actor.Value, cancellationToken);
        return changed.IsSuccess
            ? Result<ConfirmAdminPasswordChangeResponse>.Ok(new(true, true))
            : Result<ConfirmAdminPasswordChangeResponse>.Fail(changed.Errors);
    }

    private async Task<Result<UserAuthenticationState>> GetAdminAsync(CancellationToken cancellationToken)
    {
        var (actor, error) = await authorization.GetActorAsync(true, cancellationToken);
        if (error is not null)
        {
            return Result<UserAuthenticationState>.Fail(error);
        }

        return actor!.Role == AccountRole.Admin ? Result<UserAuthenticationState>.Ok(actor)
            : Result<UserAuthenticationState>.Fail(AdministrationErrors.AccessDenied);
    }
}

internal sealed class RequestAdminPasswordOtpValidator : AbstractValidator<RequestAdminPasswordOtpCommand>
{
    public RequestAdminPasswordOtpValidator()
    {
        RuleFor(command => command.CurrentPassword).Cascade(CascadeMode.Stop)
            .NotEmpty().WithErrorCode("Account.CurrentPasswordRequired").WithMessage((_, _) => ErrorMessage.PasswordRequired)
            .MaximumLength(1024).WithErrorCode("Account.CurrentPasswordInvalid").WithMessage((_, _) => ErrorMessage.CurrentPasswordInvalid);
    }
}

internal sealed class VerifyAdminPasswordOtpValidator : AbstractValidator<VerifyAdminPasswordOtpCommand>
{
    public VerifyAdminPasswordOtpValidator(IPasswordResetPolicy policy)
    {
        RuleFor(command => command.RequestId).NotEmpty().WithErrorCode("PasswordReset.RequestIdRequired")
            .WithMessage((_, _) => ErrorMessage.PasswordChallengeIdRequired);
        RuleFor(command => command.Otp).Cascade(CascadeMode.Stop).NotEmpty().WithErrorCode("PasswordReset.OtpRequired")
            .WithMessage((_, _) => ErrorMessage.PasswordChallengeOtpInvalid)
            .Must(otp => otp.Length == policy.OtpLength && otp.All(char.IsAsciiDigit)).WithErrorCode("PasswordReset.OtpInvalid")
            .WithMessage((_, _) => ErrorMessage.PasswordChallengeOtpInvalid);
    }
}

internal sealed class ConfirmAdminPasswordChangeValidator : AbstractValidator<ConfirmAdminPasswordChangeCommand>
{
    public ConfirmAdminPasswordChangeValidator()
    {
        RuleFor(command => command.RequestId).NotEmpty().WithErrorCode("PasswordReset.RequestIdRequired")
            .WithMessage((_, _) => ErrorMessage.PasswordChallengeIdRequired);
        RuleFor(command => command.ChangeToken).NotEmpty().WithErrorCode("PasswordReset.ResetTokenRequired")
            .WithMessage((_, _) => ErrorMessage.PasswordChallengeTokenInvalid)
            .MaximumLength(1024).WithErrorCode("PasswordReset.ResetTokenInvalid")
            .WithMessage((_, _) => ErrorMessage.PasswordChallengeTokenInvalid);
        RuleFor(command => command.NewPassword).NotEmpty().WithErrorCode("Account.NewPasswordRequired")
            .WithMessage((_, _) => AccountErrors.NewPasswordRequired.Message)
            .MaximumLength(1024).WithErrorCode("Account.NewPasswordInvalid")
            .WithMessage((_, _) => AccountErrors.NewPasswordInvalid.Message);
        RuleFor(command => command.ConfirmPassword).NotEmpty().WithErrorCode("PasswordReset.ConfirmPasswordRequired")
            .WithMessage((_, _) => ErrorMessage.PasswordConfirmationMismatch)
            .Equal(command => command.NewPassword).WithErrorCode("PasswordReset.PasswordConfirmationMismatch")
            .WithMessage((_, _) => ErrorMessage.PasswordConfirmationMismatch);
    }
}
