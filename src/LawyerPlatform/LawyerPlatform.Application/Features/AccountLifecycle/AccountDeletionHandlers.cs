using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Auth.PasswordChallenges;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Application.Features.AccountLifecycle;

public sealed record DeletionChallengeResponse(Guid ChallengeId, int ExpiresInSeconds, int ResendAfterSeconds);
public sealed record RequestAccountDeletionOtpCommand : ICommand<DeletionChallengeResponse>;
public sealed record ConfirmAccountDeletionCommand(Guid ChallengeId, string Otp) : IPermanentDeletionCommand
{
    public string AuditAction => "Account.SelfHardDeleted";
    public IFormattable? AuditEntityId => null; // The locked profile supplies this ID, never the request.
}

internal sealed class ConfirmAccountDeletionValidator : AbstractValidator<ConfirmAccountDeletionCommand>
{
    public ConfirmAccountDeletionValidator(IPasswordResetPolicy policy)
    {
        RuleFor(c => c.ChallengeId).NotEmpty().WithErrorCode("AccountDeletion.ChallengeInvalid")
            .WithMessage((_, _) => ErrorMessage.PasswordChallengeIdRequired);
        RuleFor(c => c.Otp).Must(otp => otp?.Length == policy.OtpLength && otp.All(char.IsAsciiDigit))
            .WithErrorCode("AccountDeletion.OtpInvalid").WithMessage((_, _) => ErrorMessage.PasswordChallengeOtpInvalid);
    }
}

internal sealed class AccountDeletionHandlers(AccountOwner owner, IHardDeleteStore store, PermanentDeletionService deletion,
    PasswordChallengeService challenges, IPasswordResetPolicy policy, IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork)
    : ICommandHandler<RequestAccountDeletionOtpCommand, DeletionChallengeResponse>,
      ICommandHandler<ConfirmAccountDeletionCommand, bool>
{
    public async Task<Result<DeletionChallengeResponse>> Handle(RequestAccountDeletionOtpCommand request,
        CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        BuildingBlock.Application.Email.EmailMessage message;
        await using (var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken))
        {
            var read = await owner.ResolveAsync(true, true, cancellationToken);
            if (read.IsFailure) return Result<DeletionChallengeResponse>.Fail(read.Errors);
            var account = read.Value.Tracked!;
            var state = await store.InspectAccountAsync(read.Value, account.Role, cancellationToken);
            if (state.Blockers.Count != 0) return Result<DeletionChallengeResponse>.Fail(state.Blockers);

            var issued = await challenges.StageAsync(account, PasswordChallengePurpose.AccountDeletion, id, cancellationToken);
            if (issued.IsFailure) return Result<DeletionChallengeResponse>.Fail(issued.Errors);
            message = issued.Value;
            await transaction.CommitAsync(cancellationToken);
        }
        await challenges.DeliverAsync(message, cancellationToken);
        return Result<DeletionChallengeResponse>.Ok(new(id, checked(policy.OtpExpirationMinutes * 60), policy.ResendCooldownSeconds));
    }

    // No transaction marker: TransactionBehavior would roll back a failed OTP's persisted counter.
    public async Task<Result<bool>> Handle(ConfirmAccountDeletionCommand request, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var read = await owner.ResolveAsync(true, true, cancellationToken);
        if (read.IsFailure) return Result<bool>.Fail(read.Errors);

        var account = read.Value.Tracked!;
        var verified = await challenges.VerifyDeletionAsync(account, request.ChallengeId, request.Otp, cancellationToken);
        if (verified.IsFailure)
        {
            await transaction.CommitAsync(cancellationToken);
            return Result<bool>.Fail(verified.Errors);
        }

        var state = await store.InspectAccountAsync(read.Value, account.Role, cancellationToken);
        if (state.Blockers.Count != 0) return Result<bool>.Fail(state.Blockers);
        var result = await deletion.ExecuteAsync(state, request, cancellationToken);
        if (result.IsSuccess) await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
