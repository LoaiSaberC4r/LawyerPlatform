using BuildingBlock.Application.Email;
using LawyerPlatform.Domain.Accounts;

namespace LawyerPlatform.Application.Notifications.Email;

public interface IPasswordResetOtpEmailFactory
{
    EmailMessage Create(string recipientEmail, string otp, int expirationMinutes,
        PasswordChallengePurpose purpose = PasswordChallengePurpose.ForgotPassword);
}
