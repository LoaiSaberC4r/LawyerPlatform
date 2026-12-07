using FluentValidation;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Application.Features.Auth.ForgotPassword.VerifyOtp;

internal sealed class VerifyPasswordResetOtpCommandValidator
    : AbstractValidator<VerifyPasswordResetOtpCommand>
{
    public VerifyPasswordResetOtpCommandValidator(IPasswordResetPolicy policy)
    {
        RuleFor(command => command.RequestId)
            .NotEmpty().WithErrorCode("PasswordReset.RequestIdRequired");

        RuleFor(command => command.Otp).Cascade(CascadeMode.Stop)
            .NotEmpty().WithErrorCode("PasswordReset.OtpRequired").WithMessage((_, _) => ErrorMessage.PasswordChallengeOtpInvalid)
            .Must(otp => otp.Length == policy.OtpLength && otp.All(char.IsAsciiDigit))
            .WithErrorCode("PasswordReset.OtpInvalid").WithMessage((_, _) => ErrorMessage.PasswordChallengeOtpInvalid);
    }
}
