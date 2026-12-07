using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.Auth.PasswordChallenges;
using LawyerPlatform.Domain.Accounts;

namespace LawyerPlatform.Application.Features.Auth.ForgotPassword.ResetPassword;

internal sealed class ResetPasswordCommandHandler(PasswordChallengeService challenges)
    : ICommandHandler<ResetPasswordCommand, ResetPasswordResponse>
{
    public async Task<Result<ResetPasswordResponse>> Handle(ResetPasswordCommand command, CancellationToken cancellationToken)
    {
        var result = await challenges.CompleteAsync(command.RequestId, command.ResetToken, command.NewPassword,
            PasswordChallengePurpose.ForgotPassword, null, cancellationToken);
        return result.IsSuccess ? Result<ResetPasswordResponse>.Ok(new(true)) : Result<ResetPasswordResponse>.Fail(result.Errors);
    }
}
