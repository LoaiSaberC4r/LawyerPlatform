using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Auth.PasswordChallenges;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Accounts;

namespace LawyerPlatform.Application.Features.Auth.ForgotPassword.RequestOtp;

internal sealed class RequestPasswordResetOtpCommandHandler(
    IReadRepository<UserAccount, LawyerPlatformReadPersistence> accountReader,
    IAccountIdentifierNormalizer normalizer,
    PasswordChallengeService challenges)
    : ICommandHandler<RequestPasswordResetOtpCommand, RequestPasswordResetOtpResponse>
{
    public async Task<Result<RequestPasswordResetOtpResponse>> Handle(
        RequestPasswordResetOtpCommand command, CancellationToken cancellationToken)
    {
        var email = normalizer.NormalizeEmail(command.Email);
        var account = await accountReader.FirstOrDefaultAsync(new PasswordResetAccountByNormalizedEmailSpec(email), cancellationToken);
        return await challenges.RequestAsync(account?.Id, PasswordChallengePurpose.ForgotPassword, null, null, cancellationToken, email);
    }
}
