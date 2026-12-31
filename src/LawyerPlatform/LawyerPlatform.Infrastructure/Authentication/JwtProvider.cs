using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using BuildingBlock.Application.Time;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Infrastructure.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace LawyerPlatform.Infrastructure.Authentication;

internal sealed class JwtProvider(
    IOptions<JwtOptions> options,
    IDateTimeProvider clock)
    : IJwtProvider
{
    public JwtToken GenerateToken(UserAccount account, PasswordLifecycleState passwordLifecycle)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(passwordLifecycle);

        var jwtOptions = options.Value;
        var nowUtc = clock.UtcNow;
        var regularExpiry = nowUtc.AddMinutes(jwtOptions.AccessTokenExpirationMinutes);
        var effectiveExpiry = regularExpiry;
        if (passwordLifecycle.PasswordChangeRequired && account.Role == AccountRole.Admin)
        {
            effectiveExpiry = nowUtc.AddMinutes(Math.Min(jwtOptions.AccessTokenExpirationMinutes,
                jwtOptions.RestrictedAdminTokenExpirationMinutes));
        }
        else if (!passwordLifecycle.PasswordChangeRequired && passwordLifecycle.PasswordExpiresOnUtc is { } passwordExpiry &&
            passwordExpiry < regularExpiry)
        {
            effectiveExpiry = DateTime.SpecifyKind(passwordExpiry, DateTimeKind.Utc);
        }

        var claims = new[]
        {
            new Claim(LawyerPlatformClaimTypes.Subject, account.Id.ToString()),
            new Claim(LawyerPlatformClaimTypes.Email, account.Email),
            new Claim(LawyerPlatformClaimTypes.PreferredUserName, account.UserName),
            new Claim(LawyerPlatformClaimTypes.Role, account.Role.ToString()),
            new Claim(LawyerPlatformClaimTypes.PasswordChangeRequired, passwordLifecycle.PasswordChangeRequired.ToString(CultureInfo.InvariantCulture).ToLowerInvariant()),
            new Claim(LawyerPlatformClaimTypes.PasswordChangeReason, passwordLifecycle.PasswordChangeReason.ToString()),
            new Claim(LawyerPlatformClaimTypes.CredentialVersion, account.CredentialVersion.ToString(CultureInfo.InvariantCulture))
        };

        return Sign(claims, jwtOptions.Audience, nowUtc, effectiveExpiry);
    }

    public JwtToken GenerateManagementToken(UserAccount account, PasswordLifecycleState passwordLifecycle)
    {
        if (account.Status != AccountStatus.Inactive || !AccountLifecyclePolicy.IsOwnerRole(account.Role) ||
            passwordLifecycle.PasswordChangeRequired)
            throw new InvalidOperationException("Account cannot start an account management session.");

        var now = clock.UtcNow;
        var expiry = now.AddMinutes(options.Value.ManagementTokenExpirationMinutes);
        if (passwordLifecycle.PasswordExpiresOnUtc is { } passwordExpiry && passwordExpiry < expiry)
            expiry = DateTime.SpecifyKind(passwordExpiry, DateTimeKind.Utc);

        return Sign([
            new Claim(LawyerPlatformClaimTypes.Subject, account.Id.ToString()),
            new Claim(LawyerPlatformClaimTypes.Purpose, LawyerPlatformClaimTypes.Management),
            new Claim(LawyerPlatformClaimTypes.AccountKind, account.Role.ToString()),
            new Claim(LawyerPlatformClaimTypes.CredentialVersion, account.CredentialVersion.ToString(CultureInfo.InvariantCulture)),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        ], options.Value.ManagementAudience, now, expiry);
    }

    private JwtToken Sign(Claim[] claims, string audience, DateTime nowUtc, DateTime effectiveExpiry)
    {
        var jwtOptions = options.Value;
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: jwtOptions.Issuer,
            audience: audience,
            claims: claims,
            notBefore: nowUtc,
            expires: effectiveExpiry,
            signingCredentials: credentials);

        return new JwtToken(new JwtSecurityTokenHandler().WriteToken(token), effectiveExpiry);
    }
}
