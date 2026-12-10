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

namespace LawyerPlatform.Application.Features.AdminLawyers.VerifyDocument;

public sealed record VerifyLawyerDocumentCommand(Guid LawyerId, Guid DocumentId, string? RowVersion)
    : ICommand<LawyerDocumentReviewResponse>, ITransactionalCommand<LawyerPlatformWritePersistence>, IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.Lawyers.View, Permissions.Lawyers.ViewDocuments, Permissions.Lawyers.VerifyDocuments];
}

internal sealed class VerifyLawyerDocumentCommandValidator : AbstractValidator<VerifyLawyerDocumentCommand>
{
    public VerifyLawyerDocumentCommandValidator()
    {
        RuleFor(command => command.LawyerId).NotEmpty();
        RuleFor(command => command.DocumentId).NotEmpty();
        RuleFor(command => command.RowVersion).Must(value => RowVersionCodec.DecodeDocumentReviewToken(value) is not null)
            .WithErrorCode("Lawyer.InvalidRowVersion").WithMessage(_ => ErrorMessage.InvalidRowVersion);
    }
}

internal sealed class VerifyLawyerDocumentCommandHandler(LawyerDocumentReviewService service)
    : ICommandHandler<VerifyLawyerDocumentCommand, LawyerDocumentReviewResponse>
{
    public Task<Result<LawyerDocumentReviewResponse>> Handle(VerifyLawyerDocumentCommand command, CancellationToken cancellationToken)
        => service.ReviewAsync(command.LawyerId, command.DocumentId, command.RowVersion,
            LawyerDocumentVerificationStatus.Verified, null, cancellationToken);
}
