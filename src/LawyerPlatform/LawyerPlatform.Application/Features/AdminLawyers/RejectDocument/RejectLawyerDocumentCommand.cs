using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Features.AdminLawyers.Common;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Application.Features.AdminLawyers.RejectDocument;

public sealed record RejectLawyerDocumentCommand(Guid LawyerId, Guid DocumentId, string? Reason, string? RowVersion)
    : ICommand<LawyerDocumentReviewResponse>, ITransactionalCommand<LawyerPlatformWritePersistence>, IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.Lawyers.View, Permissions.Lawyers.ViewDocuments, Permissions.Lawyers.RejectDocuments];
}

internal sealed class RejectLawyerDocumentCommandValidator : AbstractValidator<RejectLawyerDocumentCommand>
{
    public RejectLawyerDocumentCommandValidator()
    {
        RuleFor(command => command.LawyerId).NotEmpty();
        RuleFor(command => command.DocumentId).NotEmpty();
        RuleFor(command => command.RowVersion).Must(value => RowVersionCodec.DecodeDocumentReviewToken(value) is not null)
            .WithErrorCode("Lawyer.InvalidRowVersion").WithMessage(_ => ErrorMessage.InvalidRowVersion);
        RuleFor(command => command.Reason)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithErrorCode("LawyerDocument.RejectionReasonRequired").WithMessage(_ => ErrorMessage.LawyerDocumentRejectionReasonRequired)
            .Must(reason => reason!.Trim().Length <= LawyerDocumentVerificationRules.MaximumRejectionReasonLength)
            .WithErrorCode("LawyerDocument.RejectionReasonTooLong").WithMessage(_ => ErrorMessage.LawyerDocumentRejectionReasonTooLong);
    }
}

internal sealed class RejectLawyerDocumentCommandHandler(LawyerDocumentReviewService service)
    : ICommandHandler<RejectLawyerDocumentCommand, LawyerDocumentReviewResponse>
{
    public Task<Result<LawyerDocumentReviewResponse>> Handle(RejectLawyerDocumentCommand command, CancellationToken cancellationToken)
        => service.ReviewAsync(command.LawyerId, command.DocumentId, command.RowVersion,
            LawyerDocumentVerificationStatus.Rejected, command.Reason, cancellationToken);
}
