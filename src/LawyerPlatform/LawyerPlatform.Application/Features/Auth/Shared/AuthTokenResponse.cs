using System.Text.Json.Serialization;

namespace LawyerPlatform.Application.Features.Auth.Common;

public sealed record AuthTokenResponse(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AccessToken,
    string TokenType,
    DateTime ExpiresOnUtc,
    string Role,
    bool IsFirstLogin,
    DateTime PasswordChangedOnUtc,
    DateTime? PasswordExpiresOnUtc,
    bool PasswordExpired,
    bool PasswordChangeRequired,
    string PasswordChangeReason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SessionType = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ManagementToken = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AccountStatus = null);
