using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using LawyerPlatform.Application.Behaviors;
using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Lawyers;

namespace LawyerPlatform.Application.Features.Lawyers.DeleteDocument;

public sealed record DeleteDocumentCommand(Guid DocumentId, string RowVersion)
    : ICommand, ITransactionalCommand<LawyerPlatformWritePersistence>, IRequiresCurrentLawyerAgreements;

internal sealed class DeleteDocumentCommandValidator : AbstractValidator<DeleteDocumentCommand>
{
    public DeleteDocumentCommandValidator()
    {
        RuleFor(command => command.DocumentId).NotEmpty();
        RuleFor(command => command.RowVersion)
            .Must(value => RowVersionCodec.TryDecode(value, out _))
            .WithErrorCode("Lawyer.InvalidRowVersion");
    }
}

internal sealed class DeleteDocumentCommandHandler(
    ICurrentUser currentUser,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork,
    IConcurrencyTokenManager concurrencyTokenManager,
    ILawyerDocumentPolicy documentPolicy,
    IStoredFileAvailability storedFileAvailability,
    IDateTimeProvider clock)
    : ICommandHandler<DeleteDocumentCommand>
{
    public async Task<Result> Handle(DeleteDocumentCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Result.Fail(LawyerApplicationErrors.AccountNotFound);
        }

        var profile = await unitOfWork.WriteRepository<LawyerProfile>()
            .FirstOrDefaultAsync(new LawyerAggregateByUserAccountIdSpecification(userId), cancellationToken);
        if (profile is null)
        {
            return Result.Fail(LawyerErrors.DocumentNotFound);
        }

        var document = profile.Documents.SingleOrDefault(item => item.Id == command.DocumentId && !item.IsDeleted);
        if (document is null)
        {
            return Result.Fail(LawyerErrors.DocumentNotFound);
        }

        var rowVersion = RowVersionCodec.Decode(command.RowVersion);
        if (rowVersion.IsFailure)
        {
            return Result.Fail(rowVersion.Errors);
        }

        if (!document.RowVersion.AsSpan().SequenceEqual(rowVersion.Value))
        {
            return Result.Fail(LawyerErrors.ConcurrencyConflict);
        }

        var availableReplacements = new HashSet<Guid>();
        foreach (var candidate in profile.GetTrustedReplacementCandidates(document.Id, documentPolicy.RequiredDocumentTypes))
        {
            if (await storedFileAvailability.ExistsAsync(candidate.StorageKey, cancellationToken))
            {
                availableReplacements.Add(candidate.Id);
                break;
            }
        }

        var nowUtc = clock.UtcNow;
        var remove = profile.RemoveDocument(document.Id, documentPolicy.RequiredDocumentTypes, availableReplacements, nowUtc);
        if (remove.IsFailure)
        {
            return remove;
        }

        concurrencyTokenManager.SetOriginalRowVersion(document, rowVersion.Value);
        profile.ModifiedOnUtc = nowUtc;
        concurrencyTokenManager.MarkPropertyModified(profile, item => item.ApprovalStatus);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }
}
