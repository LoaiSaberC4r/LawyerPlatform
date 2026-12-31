namespace LawyerPlatform.Infrastructure.Options;

public sealed class JwtOptions
{
    public const string SectionName = "Authentication:Jwt";

    public string Issuer { get; init; } = string.Empty;
    public string Audience { get; init; } = string.Empty;
    public string Key { get; init; } = string.Empty;
    public string ManagementAudience => Audience + ".AccountManagement";
    public int ManagementTokenExpirationMinutes { get; init; } = 15;
    public int AccessTokenExpirationMinutes { get; init; } = 60;
    public int RestrictedAdminTokenExpirationMinutes { get; init; } = 10;
}
