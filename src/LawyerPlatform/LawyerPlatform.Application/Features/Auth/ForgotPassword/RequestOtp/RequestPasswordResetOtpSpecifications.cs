using BuildingBlock.Domain.Specification;
using LawyerPlatform.Domain.Accounts;

namespace LawyerPlatform.Application.Features.Auth.ForgotPassword.RequestOtp;

internal sealed record PasswordResetAccountSnapshot(Guid Id);

internal sealed class PasswordResetAccountByNormalizedEmailSpec
    : Specification<UserAccount, PasswordResetAccountSnapshot>
{
    public PasswordResetAccountByNormalizedEmailSpec(string normalizedEmail)
    {
        AddCriteria(account => account.NormalizedEmail == normalizedEmail &&
            (account.Role != AccountRole.Admin || account.Status == AccountStatus.Active));
        Select(account => new PasswordResetAccountSnapshot(account.Id));
    }
}
