using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.Auth.PasswordChallenges;
using LawyerPlatform.Domain.Accounts;

namespace LawyerPlatform.Application.Features.Auth.ForgotPassword.VerifyOtp;

internal sealed class VerifyPasswordResetOtpCommandHandler(PasswordChallengeService challenges)
    : ICommandHandler<VerifyPasswordResetOtpCommand, VerifyPasswordResetOtpResponse>
{
    public async Task<Result<VerifyPasswordResetOtpResponse>> Handle(
        VerifyPasswordResetOtpCommand command, CancellationToken cancellationToken)
    {
        var verified = await challenges.VerifyAsync(command.RequestId, command.Otp,
            PasswordChallengePurpose.ForgotPassword, null, cancellationToken);
        return verified.IsSuccess
            ? Result<VerifyPasswordResetOtpResponse>.Ok(new(verified.Value.Token, verified.Value.ExpiresInSeconds))
            : Result<VerifyPasswordResetOtpResponse>.Fail(verified.Errors);
    }
}
