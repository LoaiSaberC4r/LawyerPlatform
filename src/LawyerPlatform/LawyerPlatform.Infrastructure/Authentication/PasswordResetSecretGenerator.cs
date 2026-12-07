using System.Security.Cryptography;
using LawyerPlatform.Application.Abstractions.Authentication;

namespace LawyerPlatform.Infrastructure.Authentication;

internal sealed class PasswordResetSecretGenerator(IPasswordResetPolicy policy) : IPasswordResetSecretGenerator
{
    public string GenerateOtp()
        => RandomNumberGenerator.GetString("0123456789", policy.OtpLength);

    public string GenerateResetToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}
