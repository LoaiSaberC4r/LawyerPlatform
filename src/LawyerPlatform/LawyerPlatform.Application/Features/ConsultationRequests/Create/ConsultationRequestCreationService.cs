using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.Specification;
using LawyerPlatform.Application.Abstractions.Consultations;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Application.Features.AccountLifecycle;
using LawyerPlatform.Application.Features.PublicLawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.ReferenceData;
using LawyerPlatform.Application.Notifications.Email;

namespace LawyerPlatform.Application.Features.ConsultationRequests.Create;

public sealed record CreateConsultationRequestResponse(
    Guid Id,
    string ReferenceNumber,
    string ConsultationType,
    decimal? ConsultationPrice,
    string Status,
    DateTime CreatedOnUtc);

internal sealed class ConsultationRequestCreationService(
    IReadRepository<LawyerProfile, LawyerPlatformReadPersistence> lawyerReader,
    IReadRepository<LegalSpecialization, LawyerPlatformReadPersistence> specializationReader,
    IConsultationReferenceNumberGenerator referenceNumberGenerator,
    IConsultationRequestCreationPersistence creationPersistence,
    IAccountLifecycleStore lifecycle,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork,
    ILawyerDocumentPolicy documentPolicy,
    IConsultationSchedulingTimeZone schedulingTimeZone,
    EmailNotificationCoordinator emailNotifications,
    IFrontendUrlsProvider frontendUrls,
    IDateTimeProvider clock,
    LegalAgreementAcceptanceService agreements)
{
    private const int MaximumReferenceNumberAttempts = 5;

    public async Task<Result<CreateConsultationRequestResponse>> CreateGuestAsync(
        Guid lawyerId,
        ConsultationType consultationType,
        int? legalSpecializationId,
        string fullName,
        string phoneNumber,
        string? email,
        string description,
        DateTime? preferredAppointmentOnUtc,
        IReadOnlyList<LegalAgreementAcceptanceInput?>? inputs,
        CancellationToken cancellationToken)
    {
        var submission = await agreements.ValidateSubmissionAsync(LegalAgreementActorType.Guest, null, inputs, cancellationToken);
        if (submission.IsFailure)
        {
            return Result<CreateConsultationRequestResponse>.Fail(submission.Errors);
        }

        return await CreateAsync(
            null,
            lawyerId,
            consultationType,
            legalSpecializationId,
            fullName,
            phoneNumber,
            email,
            description,
            preferredAppointmentOnUtc,
            null,
            null,
            null,
            null,
            submission.Value,
            cancellationToken);
    }

    public async Task<Result<CreateConsultationRequestResponse>> CreateClientAsync(
        Guid clientProfileId,
        Guid lawyerId,
        ConsultationType consultationType,
        int? legalSpecializationId,
        string requesterName,
        string requesterEmail,
        string requesterPhoneNumber,
        string description,
        DateTime? preferredAppointmentOnUtc,
        CancellationToken cancellationToken)
        => await CreateAsync(
            clientProfileId,
            lawyerId,
            consultationType,
            legalSpecializationId,
            null,
            null,
            null,
            description,
            preferredAppointmentOnUtc,
            requesterName,
            requesterEmail,
            requesterPhoneNumber,
            clientProfileId.ToString("N"),
            null,
            cancellationToken);

    private async Task<Result<CreateConsultationRequestResponse>> CreateAsync(
        Guid? clientProfileId,
        Guid lawyerId,
        ConsultationType consultationType,
        int? legalSpecializationId,
        string? guestFullName,
        string? guestPhoneNumber,
        string? guestEmail,
        string description,
        DateTime? preferredAppointmentOnUtc,
        string? persistedRequesterName,
        string? persistedRequesterEmail,
        string? persistedRequesterPhoneNumber,
        string? requesterIdentity,
        IReadOnlyList<LegalAgreementAcceptanceInput>? guestAgreements,
        CancellationToken cancellationToken)
    {
        var specializationNameAr = "غير محدد";
        var specializationNameEn = "Not specified";
        if (legalSpecializationId is { } specializationId)
        {
            var specialization = await specializationReader.FirstOrDefaultAsync(
                new ConsultationSpecializationByIdSpecification(specializationId),
                cancellationToken);
            if (specialization is null)
            {
                return Result<CreateConsultationRequestResponse>.Fail(LegalSpecializationErrors.NotFound);
            }

            if (!specialization.IsActive)
            {
                return Result<CreateConsultationRequestResponse>.Fail(
                    LawyerPlatform.Application.Features.Lawyers.Common.LawyerApplicationErrors.SpecializationInactive);
            }

            specializationNameAr = specialization.NameAr;
            specializationNameEn = specialization.NameEn;
        }

        if (!await lifecycle.LockForConsultationAsync(lawyerId, clientProfileId, cancellationToken))
            return Result<CreateConsultationRequestResponse>.Fail(ConsultationRequestErrors.LawyerUnavailable);

        var lawyer = await lawyerReader.FirstOrDefaultAsync(
            new EligibleLawyerForConsultationSpecification(lawyerId, documentPolicy),
            cancellationToken);
        if (lawyer is null)
        {
            return Result<CreateConsultationRequestResponse>.Fail(ConsultationRequestErrors.LawyerUnavailable);
        }

        if (legalSpecializationId is { } requestedSpecializationId &&
            !lawyer.ActiveSpecializationIds.Contains(requestedSpecializationId))
        {
            return Result<CreateConsultationRequestResponse>.Fail(
                ConsultationRequestErrors.SpecializationNotOfferedByLawyer);
        }

        var nowUtc = clock.UtcNow;
        if (preferredAppointmentOnUtc is { } preferred &&
            (preferred.Kind != DateTimeKind.Utc || preferred <= nowUtc))
        {
            return Result<CreateConsultationRequestResponse>.Fail(
                ConsultationRequestErrors.PreferredAppointmentMustBeFuture);
        }

        if (consultationType == ConsultationType.Online && !lawyer.HasConsultationSettings)
        {
            return Result<CreateConsultationRequestResponse>.Fail(
                ConsultationRequestErrors.LawyerAvailabilityNotConfigured);
        }

        if (preferredAppointmentOnUtc is { } appointmentOnUtc)
        {
            if (!lawyer.HasConsultationSettings ||
                !lawyer.Availability.Any(period => period.ConsultationType == consultationType))
            {
                return Result<CreateConsultationRequestResponse>.Fail(
                    ConsultationRequestErrors.LawyerAvailabilityNotConfigured);
            }

            var localAppointment = schedulingTimeZone.ConvertUtcToBusinessLocal(appointmentOnUtc);
            var availability = lawyer.Availability.SingleOrDefault(
                period => period.ConsultationType == consultationType &&
                          period.DayOfWeek == localAppointment.DayOfWeek);
            if (availability is null)
            {
                return Result<CreateConsultationRequestResponse>.Fail(
                    ConsultationRequestErrors.LawyerNotAvailableOnSelectedDay);
            }

            var localTime = TimeOnly.FromDateTime(localAppointment);
            if (localTime < availability.StartTime || localTime > availability.EndTime)
            {
                return Result<CreateConsultationRequestResponse>.Fail(
                    ConsultationRequestErrors.OutsideLawyerWorkingHours);
            }
        }

        for (var attempt = 0; attempt < MaximumReferenceNumberAttempts; attempt++)
        {
            var referenceNumber = referenceNumberGenerator.Generate();
            var creation = clientProfileId is { } clientId
                ? ConsultationRequest.CreateForClient(
                    referenceNumber,
                    clientId,
                    lawyerId,
                    consultationType,
                    legalSpecializationId,
                    description,
                    preferredAppointmentOnUtc,
                    nowUtc,
                    consultationType == ConsultationType.Online
                        ? lawyer.OnlineConsultationPrice
                        : null)
                : ConsultationRequest.CreateForGuest(
                    referenceNumber,
                    guestFullName!,
                    guestPhoneNumber!,
                    guestEmail,
                    lawyerId,
                    consultationType,
                    legalSpecializationId,
                    description,
                    preferredAppointmentOnUtc,
                    nowUtc,
                    consultationType == ConsultationType.Online
                        ? lawyer.OnlineConsultationPrice
                        : null);
            if (creation.IsFailure)
            {
                return Result<CreateConsultationRequestResponse>.Fail(creation.Errors);
            }

            var request = creation.Value;
            if (!await creationPersistence.TryAddAsync(request, cancellationToken))
            {
                continue;
            }

            if (guestAgreements is not null && agreements.StageGuest(request, guestAgreements) is { } error)
            {
                return Result<CreateConsultationRequestResponse>.Fail(error);
            }

            await emailNotifications.QueueConsultationCreatedAsync(
                request,
                new ConsultationCreationEmailContext(
                    lawyer.UserAccountId,
                    lawyer.FullName,
                    lawyer.Email,
                    persistedRequesterName ?? request.GuestFullName!,
                    persistedRequesterEmail ?? request.GuestEmail,
                    persistedRequesterPhoneNumber ?? request.GuestPhoneNumber!,
                    requesterIdentity ?? request.Id.ToString("N"),
                    specializationNameAr,
                    specializationNameEn,
                    lawyer.PrimaryOffice?.PublicPhoneNumber,
                    frontendUrls.ConsultationTrackingUrl),
                cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Result<CreateConsultationRequestResponse>.Ok(new CreateConsultationRequestResponse(
                request.Id,
                request.ReferenceNumber,
                request.ConsultationType.ToString(),
                request.ConsultationPrice,
                request.Status.ToString(),
                request.CreatedOnUtc));
        }

        return Result<CreateConsultationRequestResponse>.Fail(
            ConsultationRequestErrors.ReferenceNumberConflict);
    }
}

internal sealed record EligibleConsultationLawyerSnapshot(
    Guid Id,
    Guid UserAccountId,
    string FullName,
    string Email,
    IReadOnlyList<int> ActiveSpecializationIds,
    bool HasConsultationSettings,
    decimal? OnlineConsultationPrice,
    IReadOnlyList<EligibleLawyerAvailabilitySnapshot> Availability,
    EligibleLawyerOfficeContactSnapshot? PrimaryOffice);

internal sealed record EligibleLawyerOfficeContactSnapshot(
    string? PublicPhoneNumber);

internal sealed record EligibleLawyerAvailabilitySnapshot(
    ConsultationType ConsultationType,
    DayOfWeek DayOfWeek,
    TimeOnly StartTime,
    TimeOnly EndTime);

internal sealed class EligibleLawyerForConsultationSpecification
    : PublicLawyerSpecification<EligibleConsultationLawyerSnapshot>
{
    public EligibleLawyerForConsultationSpecification(Guid lawyerId, ILawyerDocumentPolicy documentPolicy)
    {
        AddCriteria(profile => profile.Id == lawyerId);
        ApplyPublicEligibility(documentPolicy);
        UseNoTracking();
        Select(profile => new EligibleConsultationLawyerSnapshot(
            profile.Id,
            profile.UserAccountId,
            profile.FullName,
            profile.UserAccount.Email,
            profile.Specializations
                .Where(item => item.LegalSpecialization.IsActive)
                .Select(item => item.LegalSpecializationId)
                .ToArray(),
            profile.ConsultationSettings != null,
            profile.ConsultationSettings == null
                ? null
                : profile.ConsultationSettings.OnlineConsultationPrice,
            profile.ConsultationSettings == null
                ? Array.Empty<EligibleLawyerAvailabilitySnapshot>()
                : profile.ConsultationSettings.Availability
                    .Select(item => new EligibleLawyerAvailabilitySnapshot(
                        item.ConsultationType,
                        item.DayOfWeek,
                        item.StartTime,
                        item.EndTime))
                    .ToArray(),
            profile.Offices
                .Where(office => office.IsPrimary && office.IsActive)
                .Select(office => new EligibleLawyerOfficeContactSnapshot(
                    office.PublicPhoneNumber))
                .FirstOrDefault()));
    }
}

internal sealed record ConsultationSpecializationSnapshot(
    int Id,
    bool IsActive,
    string NameAr,
    string NameEn);

internal sealed class ConsultationSpecializationByIdSpecification
    : Specification<LegalSpecialization, ConsultationSpecializationSnapshot>
{
    public ConsultationSpecializationByIdSpecification(int id)
    {
        AddCriteria(item => item.Id == id);
        UseNoTracking();
        Select(item => new ConsultationSpecializationSnapshot(
            item.Id,
            item.IsActive,
            item.NameAr,
            item.NameEn));
    }
}
