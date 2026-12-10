using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Common.Validation;
using LawyerPlatform.Application.Features.ConsultationRequests.Create;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;

namespace LawyerPlatform.Application.Features.ConsultationRequests.CreateGuest;

public sealed record CreateGuestConsultationRequestCommand(
    Guid LawyerId,
    ConsultationType? ConsultationType,
    int? LegalSpecializationId,
    string FullName,
    string PhoneNumber,
    string? Email,
    string Description,
    DateTime? PreferredAppointmentOnUtc,
    IReadOnlyList<LegalAgreementAcceptanceInput?>? Agreements = null)
    : ICommand<CreateConsultationRequestResponse>, ITransactionalCommand<LawyerPlatformWritePersistence>;

internal sealed class CreateGuestConsultationRequestCommandValidator
    : AbstractValidator<CreateGuestConsultationRequestCommand>
{
    public CreateGuestConsultationRequestCommandValidator()
    {
        RuleFor(command => command.Agreements).Custom((items, context) =>
            LegalAgreementInputValidation.Validate(context, items, 2, 2));
        RuleFor(command => command.LawyerId).NotEmpty();
        RuleFor(command => command.ConsultationType)
            .NotNull()
            .WithErrorCode("ConsultationRequest.InvalidConsultationType")
            .IsInEnum()
            .WithErrorCode("ConsultationRequest.InvalidConsultationType");
        RuleFor(command => command.LegalSpecializationId)
            .GreaterThan(0)
            .When(command => command.LegalSpecializationId.HasValue);
        RuleFor(command => command.FullName).NotEmpty().MaximumLength(200);
        RuleFor(command => command.PhoneNumber)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithErrorCode("ConsultationRequest.PhoneNumberRequired")
            .EgyptianMobileNumber().WithErrorCode("ConsultationRequest.InvalidPhoneNumber");
        RuleFor(command => command.Email)
            .MaximumLength(320)
            .EmailAddress()
            .When(command => !string.IsNullOrWhiteSpace(command.Email));
        RuleFor(command => command.Description)
            .NotEmpty()
            .MaximumLength(ConsultationRequest.MaximumDescriptionLength);
    }
}

internal sealed class CreateGuestConsultationRequestCommandHandler(
    ConsultationRequestCreationService service)
    : ICommandHandler<CreateGuestConsultationRequestCommand, CreateConsultationRequestResponse>
{
    public Task<Result<CreateConsultationRequestResponse>> Handle(
        CreateGuestConsultationRequestCommand command,
        CancellationToken cancellationToken)
    {
        if (command.ConsultationType is not { } consultationType ||
            !Enum.IsDefined(consultationType))
        {
            return Task.FromResult(Result<CreateConsultationRequestResponse>.Fail(
                ConsultationRequestErrors.InvalidConsultationType));
        }

        return service.CreateGuestAsync(
            command.LawyerId,
            consultationType,
            command.LegalSpecializationId,
            command.FullName,
            command.PhoneNumber,
            command.Email,
            command.Description,
            command.PreferredAppointmentOnUtc,
            command.Agreements,
            cancellationToken);
    }
}
