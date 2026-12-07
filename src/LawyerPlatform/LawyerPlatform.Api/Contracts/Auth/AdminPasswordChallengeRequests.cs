namespace LawyerPlatform.Api.Contracts.Auth;

public sealed record RequestAdminPasswordOtpRequest(string CurrentPassword);

public sealed record ConfirmAdminPasswordChangeRequest(Guid RequestId, string ChangeToken, string NewPassword, string ConfirmPassword);
