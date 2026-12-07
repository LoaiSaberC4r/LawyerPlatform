using BuildingBlock.Domain.Results;
using System.Linq.Expressions;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Application.Features.BusinessExports;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LawyerPlatform.Infrastructure.BusinessExports;

internal sealed partial class BusinessExportDataReader(
    LawyerPlatformDbContext db, ILawyerDocumentPolicy documents, ILogger<BusinessExportDataReader> logger)
    : IBusinessExportDataReader
{
    public async Task<Error?> ValidateReferencesAsync(IExportLocationFilters f, CancellationToken cancellationToken)
    {
        var ids = f.SpecializationIds?.Distinct().ToArray() ?? [];
        if (ids.Length > 0 && await db.LegalSpecializations.CountAsync(
            item => ids.Contains(item.Id), cancellationToken) != ids.Length)
        {
            return BusinessExportErrors.InvalidReference;
        }

        if (f.AreaId is { } areaId)
        {
            var area = await db.Areas.Where(item => item.Id == areaId)
                .Select(item => new { item.CityId, item.City.GovernorateId }).SingleOrDefaultAsync(cancellationToken);
            return area is null ? BusinessExportErrors.InvalidReference :
                HierarchyMismatch(f.CityId, area.CityId) || HierarchyMismatch(f.GovernorateId, area.GovernorateId)
                    ? BusinessExportErrors.InvalidLocationHierarchy : null;
        }

        if (f.CityId is { } cityId)
        {
            var governorate = await db.Cities.Where(item => item.Id == cityId)
                .Select(item => (int?)item.GovernorateId).SingleOrDefaultAsync(cancellationToken);
            return governorate is null ? BusinessExportErrors.InvalidReference :
                HierarchyMismatch(f.GovernorateId, governorate.Value) ? BusinessExportErrors.InvalidLocationHierarchy : null;
        }

        return f.GovernorateId is { } governorateId &&
            !await db.Governorates.AnyAsync(item => item.Id == governorateId, cancellationToken)
                ? BusinessExportErrors.InvalidReference : null;
    }

    public async Task<IReadOnlyList<LawyerExportRow>> ReadLawyersAsync(
        LawyerExportFilters f, int limit, bool arabic, CancellationToken cancellationToken)
    {
        var search = Clean(f.SearchText);
        var approvals = f.ApprovalStatuses?.Distinct().ToArray() ?? [];
        var accounts = f.AccountStatuses?.Distinct().ToArray() ?? [];
        var specializations = f.SpecializationIds?.Distinct().ToArray() ?? [];
        var registration = Bounds(f.RegistrationDateFrom, f.RegistrationDateTo);
        var approval = Bounds(f.ApprovalDateFrom, f.ApprovalDateTo);
        var complete = ExportCompleteness.Predicate(documents.RequiredDocumentTypes, db.Database.IsSqlServer());
        var profileCompletion = db.LawyerProfiles.AsNoTracking()
            .Select(LawyerCompletionProjection(complete));

        var query =
            from item in profileCompletion
            let profile = item.Profile
            let account = profile.UserAccount
            join primary in PrimaryOffices() on profile.Id equals primary.LawyerProfileId into offices
            from office in offices.DefaultIfEmpty()
            let settings = profile.ConsultationSettings
            let online = settings != null && settings.Availability.Any(slot => slot.ConsultationType == ConsultationType.Online)
            let onsite = settings != null && settings.Availability.Any(slot => slot.ConsultationType == ConsultationType.Onsite)
            let price = settings == null ? (decimal?)null : settings.OnlineConsultationPrice
            where (search == null || profile.FullName.Contains(search) || (account.Email != null && account.Email.Contains(search)) ||
                    account.PhoneNumber.Contains(search) || (profile.ProfessionalRegistrationNumber != null &&
                        profile.ProfessionalRegistrationNumber!.Contains(search))) &&
                (approvals.Length == 0 || approvals.Contains(profile.ApprovalStatus)) &&
                (accounts.Length == 0 || accounts.Contains(account.Status)) &&
                (!f.GovernorateId.HasValue || office!.GovernorateId == f.GovernorateId) &&
                (!f.CityId.HasValue || office!.CityId == f.CityId) &&
                (!f.AreaId.HasValue || office!.AreaId == f.AreaId) &&
                (specializations.Length == 0 || profile.Specializations.Any(s => specializations.Contains(s.LegalSpecializationId))) &&
                (!registration.From.HasValue || profile.CreatedOnUtc >= registration.From) &&
                (!registration.Before.HasValue || profile.CreatedOnUtc < registration.Before) &&
                (!approval.Applied || profile.ApprovedOnUtc.HasValue) &&
                (!approval.From.HasValue || profile.ApprovedOnUtc >= approval.From) &&
                (!approval.Before.HasValue || profile.ApprovedOnUtc < approval.Before) &&
                (!f.MinimumExperience.HasValue || profile.YearsOfExperience >= f.MinimumExperience) &&
                (!f.MaximumExperience.HasValue || profile.YearsOfExperience <= f.MaximumExperience) &&
                (!f.OnlineConsultationEnabled.HasValue || online == f.OnlineConsultationEnabled) &&
                (!f.OnsiteConsultationEnabled.HasValue || onsite == f.OnsiteConsultationEnabled) &&
                (!f.MinimumConsultationPrice.HasValue || price >= f.MinimumConsultationPrice) &&
                (!f.MaximumConsultationPrice.HasValue || price <= f.MaximumConsultationPrice) &&
                (!f.ProfileCompletionStatus.HasValue || item.Complete == f.ProfileCompletionStatus) &&
                (!f.HasConsultationRequests.HasValue || db.ConsultationRequests.Any(r => r.LawyerProfileId == profile.Id) == f.HasConsultationRequests)
            orderby profile.CreatedOnUtc descending, profile.Id
            select new
            {
                profile.FullName, account.Email, account.PhoneNumber, profile.ProfessionalTitle,
                profile.ProfessionalRegistrationNumber, profile.YearsOfExperience, profile.Biography,
                Governorate = office == null ? null : arabic ? office.Governorate.NameAr : office.Governorate.NameEn,
                City = office == null ? null : arabic ? office.City.NameAr : office.City.NameEn,
                Area = office == null ? null : arabic ? office.Area.NameAr : office.Area.NameEn,
                Address = office == null ? null : office.DetailedAddress,
                Phone = office == null ? null : office.PublicPhoneNumber,
                Online = online, Onsite = onsite, Price = price, AccountStatus = account.Status, profile.ApprovalStatus,
                profile.CreatedOnUtc, profile.ApprovedOnUtc, profile.ModifiedOnUtc, item.Complete,
                DuplicateOffice = db.LawyerOffices.Count(o => o.LawyerProfileId == profile.Id && o.IsPrimary && o.IsActive) > 1,
                Specializations = profile.Specializations.OrderBy(s => s.LegalSpecialization.DisplayOrder)
                    .ThenBy(s => s.LegalSpecializationId)
                    .Select(s => arabic ? s.LegalSpecialization.NameAr : s.LegalSpecialization.NameEn).ToArray(),
                Total = db.ConsultationRequests.LongCount(r => r.LawyerProfileId == profile.Id),
                New = db.ConsultationRequests.LongCount(r => r.LawyerProfileId == profile.Id && r.Status == ConsultationRequestStatus.New),
                UnderReview = db.ConsultationRequests.LongCount(r => r.LawyerProfileId == profile.Id && r.Status == ConsultationRequestStatus.UnderReview),
                Approved = db.ConsultationRequests.LongCount(r => r.LawyerProfileId == profile.Id && r.Status == ConsultationRequestStatus.Approved),
                Rejected = db.ConsultationRequests.LongCount(r => r.LawyerProfileId == profile.Id && r.Status == ConsultationRequestStatus.Rejected),
                Completed = db.ConsultationRequests.LongCount(r => r.LawyerProfileId == profile.Id && r.Status == ConsultationRequestStatus.Completed),
                OnlineRequests = db.ConsultationRequests.LongCount(r => r.LawyerProfileId == profile.Id && r.ConsultationType == ConsultationType.Online),
                OnsiteRequests = db.ConsultationRequests.LongCount(r => r.LawyerProfileId == profile.Id && r.ConsultationType == ConsultationType.Onsite)
            };

        var rows = await query.Take(limit).AsSingleQuery().TagWith("BusinessExport.Lawyers").ToListAsync(cancellationToken);
        LogDuplicateOffices(rows.Count(r => r.DuplicateOffice));
        return rows.Select(r => new LawyerExportRow(r.FullName, r.Email, r.PhoneNumber, r.ProfessionalTitle,
            r.ProfessionalRegistrationNumber, r.YearsOfExperience, string.Join("; ", r.Specializations), r.Biography,
            r.Governorate, r.City, r.Area, r.Address, r.Phone, r.Online, r.Onsite, r.Price, r.AccountStatus, r.ApprovalStatus,
            r.CreatedOnUtc, r.ApprovedOnUtc, r.ModifiedOnUtc, r.Complete,
            new(r.Total, r.New, r.UnderReview, r.Approved, r.Rejected, r.Completed, r.OnlineRequests, r.OnsiteRequests))).ToArray();
    }

    public async Task<IReadOnlyList<ClientExportRow>> ReadClientsAsync(
        ClientExportFilters f, int limit, CancellationToken cancellationToken)
    {
        var search = Clean(f.SearchText);
        var accounts = f.AccountStatuses?.Distinct().ToArray() ?? [];
        var registration = Bounds(f.RegistrationDateFrom, f.RegistrationDateTo);
        var lastRequest = Bounds(f.LastRequestDateFrom, f.LastRequestDateTo);
        var query =
            from profile in db.ClientProfiles.AsNoTracking()
            let account = profile.UserAccount
            let total = db.ConsultationRequests.LongCount(r => r.ClientProfileId == profile.Id)
            let last = db.ConsultationRequests.Where(r => r.ClientProfileId == profile.Id).Max(r => (DateTime?)r.CreatedOnUtc)
            where (search == null || profile.FullName.Contains(search) || (account.Email != null && account.Email.Contains(search)) ||
                    account.PhoneNumber.Contains(search)) &&
                (accounts.Length == 0 || accounts.Contains(account.Status)) &&
                (!registration.From.HasValue || profile.CreatedOnUtc >= registration.From) &&
                (!registration.Before.HasValue || profile.CreatedOnUtc < registration.Before) &&
                (!f.HasConsultationRequests.HasValue || (total > 0) == f.HasConsultationRequests) &&
                (!f.MinimumRequestsCount.HasValue || total >= f.MinimumRequestsCount) &&
                (!f.MaximumRequestsCount.HasValue || total <= f.MaximumRequestsCount) &&
                (!lastRequest.Applied || last.HasValue) &&
                (!lastRequest.From.HasValue || last >= lastRequest.From) &&
                (!lastRequest.Before.HasValue || last < lastRequest.Before)
            orderby profile.CreatedOnUtc descending, profile.Id
            select new ClientExportRow(profile.FullName, account.Email, account.PhoneNumber, account.Status,
                profile.CreatedOnUtc, profile.ModifiedOnUtc,
                new ExportRequestCounts(total,
                    db.ConsultationRequests.LongCount(r => r.ClientProfileId == profile.Id && r.Status == ConsultationRequestStatus.New),
                    db.ConsultationRequests.LongCount(r => r.ClientProfileId == profile.Id && r.Status == ConsultationRequestStatus.UnderReview),
                    db.ConsultationRequests.LongCount(r => r.ClientProfileId == profile.Id && r.Status == ConsultationRequestStatus.Approved),
                    db.ConsultationRequests.LongCount(r => r.ClientProfileId == profile.Id && r.Status == ConsultationRequestStatus.Rejected),
                    db.ConsultationRequests.LongCount(r => r.ClientProfileId == profile.Id && r.Status == ConsultationRequestStatus.Completed),
                    db.ConsultationRequests.LongCount(r => r.ClientProfileId == profile.Id && r.ConsultationType == ConsultationType.Online),
                    db.ConsultationRequests.LongCount(r => r.ClientProfileId == profile.Id && r.ConsultationType == ConsultationType.Onsite)),
                db.ConsultationRequests.Where(r => r.ClientProfileId == profile.Id).Min(r => (DateTime?)r.CreatedOnUtc), last,
                db.ConsultationRequests.Where(r => r.ClientProfileId == profile.Id).Select(r => r.LawyerProfileId).Distinct().LongCount());

        return await query.Take(limit).TagWith("BusinessExport.Clients").ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ConsultationExportRow>> ReadConsultationsAsync(
        ConsultationExportFilters f, int limit, bool arabic, CancellationToken cancellationToken)
    {
        var reference = Clean(f.ReferenceNumber);
        var search = Clean(f.RequesterSearchText);
        var statuses = f.Statuses?.Distinct().ToArray() ?? [];
        var specializations = f.SpecializationIds?.Distinct().ToArray() ?? [];
        var creation = Bounds(f.CreationDateFrom, f.CreationDateTo);
        var appointment = Bounds(f.AppointmentDateFrom, f.AppointmentDateTo);
        var completion = Bounds(f.CompletionDateFrom, f.CompletionDateTo);

        var query =
            from request in db.ConsultationRequests.AsNoTracking()
            join lawyer in db.LawyerProfiles on request.LawyerProfileId equals lawyer.Id into lawyers
            from lawyer in lawyers.DefaultIfEmpty()
            join client in db.ClientProfiles on request.ClientProfileId equals (Guid?)client.Id into clients
            from client in clients.DefaultIfEmpty()
            join lawyerAccount in db.UserAccounts on lawyer!.UserAccountId equals lawyerAccount.Id into lawyerAccounts
            from lawyerAccount in lawyerAccounts.DefaultIfEmpty()
            join clientAccount in db.UserAccounts on client!.UserAccountId equals clientAccount.Id into clientAccounts
            from clientAccount in clientAccounts.DefaultIfEmpty()
            join primary in PrimaryOffices() on lawyer!.Id equals primary.LawyerProfileId into offices
            from office in offices.DefaultIfEmpty()
            let guest = request.ClientProfileId == null
            let name = guest ? request.GuestFullName : client == null ? null : client.FullName
            let email = guest ? request.GuestEmail : clientAccount == null ? null : clientAccount.Email
            let phone = guest ? request.GuestPhoneNumber : clientAccount == null ? null : clientAccount.PhoneNumber
            let price = request.ConsultationType == ConsultationType.Online ? request.ConsultationPrice : null
            where (reference == null || request.ReferenceNumber == reference) &&
                (search == null || (name != null && name.Contains(search)) || (email != null && email.Contains(search)) ||
                    (phone != null && phone.Contains(search))) &&
                (!f.LawyerId.HasValue || request.LawyerProfileId == f.LawyerId) &&
                (statuses.Length == 0 || statuses.Contains(request.Status)) &&
                (!f.RequestSource.HasValue || guest == (f.RequestSource == ExportRequestSource.Guest)) &&
                (!f.ConsultationType.HasValue || request.ConsultationType == f.ConsultationType) &&
                (specializations.Length == 0 || (request.LegalSpecializationId.HasValue &&
                    specializations.Contains(request.LegalSpecializationId.GetValueOrDefault()))) &&
                (!f.GovernorateId.HasValue || office!.GovernorateId == f.GovernorateId) &&
                (!f.CityId.HasValue || office!.CityId == f.CityId) &&
                (!f.AreaId.HasValue || office!.AreaId == f.AreaId) &&
                (!creation.From.HasValue || request.CreatedOnUtc >= creation.From) &&
                (!creation.Before.HasValue || request.CreatedOnUtc < creation.Before) &&
                (!appointment.Applied || request.PreferredAppointmentOnUtc.HasValue) &&
                (!appointment.From.HasValue || request.PreferredAppointmentOnUtc >= appointment.From) &&
                (!appointment.Before.HasValue || request.PreferredAppointmentOnUtc < appointment.Before) &&
                (!completion.Applied || request.CompletedOnUtc.HasValue) &&
                (!completion.From.HasValue || request.CompletedOnUtc >= completion.From) &&
                (!completion.Before.HasValue || request.CompletedOnUtc < completion.Before) &&
                (!f.MinimumConsultationPrice.HasValue || price >= f.MinimumConsultationPrice) &&
                (!f.MaximumConsultationPrice.HasValue || price <= f.MaximumConsultationPrice)
            orderby request.CreatedOnUtc descending, request.Id
            select new
            {
                Row = new ConsultationExportRow(request.ReferenceNumber, request.ConsultationType,
                    request.LegalSpecialization == null ? null : arabic ? request.LegalSpecialization!.NameAr : request.LegalSpecialization!.NameEn,
                    request.Status, guest ? ExportRequestSource.Guest : ExportRequestSource.Client, name, email, phone,
                    lawyer == null ? null : lawyer.FullName,
                    lawyerAccount == null ? null : lawyerAccount.Email, lawyerAccount == null ? null : lawyerAccount.PhoneNumber,
                    lawyer == null ? null : lawyer.ProfessionalRegistrationNumber,
                    office == null ? null : arabic ? office.Governorate.NameAr : office.Governorate.NameEn,
                    office == null ? null : arabic ? office.City.NameAr : office.City.NameEn,
                    office == null ? null : arabic ? office.Area.NameAr : office.Area.NameEn,
                    price, request.CreatedOnUtc, request.PreferredAppointmentOnUtc,
                    db.ConsultationRequestStatusHistory.Where(item => item.ConsultationRequestId == request.Id && item.NewStatus == ConsultationRequestStatus.UnderReview)
                        .OrderBy(item => item.ChangedOnUtc).ThenBy(item => item.Id)
                        .Select(item => (DateTime?)item.ChangedOnUtc).FirstOrDefault(),
                    db.ConsultationRequestStatusHistory.Where(item => item.ConsultationRequestId == request.Id && item.NewStatus == ConsultationRequestStatus.Approved)
                        .OrderBy(item => item.ChangedOnUtc).ThenBy(item => item.Id)
                        .Select(item => (DateTime?)item.ChangedOnUtc).FirstOrDefault(),
                    db.ConsultationRequestStatusHistory.Where(item => item.ConsultationRequestId == request.Id && item.NewStatus == ConsultationRequestStatus.Rejected)
                        .OrderBy(item => item.ChangedOnUtc).ThenBy(item => item.Id)
                        .Select(item => (DateTime?)item.ChangedOnUtc).FirstOrDefault(),
                    request.CompletedOnUtc, request.ModifiedOnUtc,
                    db.ConsultationRequestStatusHistory.Where(item => item.ConsultationRequestId == request.Id && item.OldStatus == ConsultationRequestStatus.New && item.NewStatus != ConsultationRequestStatus.New)
                        .OrderBy(item => item.ChangedOnUtc).ThenBy(item => item.Id)
                        .Select(item => (DateTime?)item.ChangedOnUtc).FirstOrDefault(),
                    db.ConsultationRequestStatusHistory.Where(item => item.ConsultationRequestId == request.Id && (item.NewStatus == ConsultationRequestStatus.Approved || item.NewStatus == ConsultationRequestStatus.Rejected))
                        .OrderBy(item => item.ChangedOnUtc).ThenBy(item => item.Id)
                        .Select(item => (DateTime?)item.ChangedOnUtc).FirstOrDefault()),
                DuplicateOffice = lawyer != null &&
                    db.LawyerOffices.Count(o => o.LawyerProfileId == lawyer.Id && o.IsPrimary && o.IsActive) > 1
            };

        var rows = await query.Take(limit).TagWith("BusinessExport.Consultations").ToListAsync(cancellationToken);
        LogDuplicateOffices(rows.Count(r => r.DuplicateOffice));
        return rows.Select(r => r.Row).ToArray();
    }

    private IQueryable<LawyerOffice> PrimaryOffices()
        => db.LawyerOffices.Where(office => office.IsPrimary && office.IsActive && office.Id ==
            db.LawyerOffices.Where(candidate => candidate.LawyerProfileId == office.LawyerProfileId &&
                                               candidate.IsPrimary && candidate.IsActive)
                .OrderBy(candidate => candidate.Id).Select(candidate => candidate.Id).FirstOrDefault());

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    private static bool HierarchyMismatch(int? requested, int actual) => requested.HasValue && requested.Value != actual;

    private static DateBounds Bounds(DateOnly? from, DateOnly? to) => new(
        from?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
        to is { } end && end < DateOnly.MaxValue ? end.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) : null,
        from.HasValue || to.HasValue);

    private sealed record DateBounds(DateTime? From, DateTime? Before, bool Applied);

    private sealed class CompletionProjection
    {
        public required LawyerProfile Profile { get; init; }
        public bool Complete { get; init; }
    }

    private static Expression<Func<LawyerProfile, CompletionProjection>> LawyerCompletionProjection(
        Expression<Func<LawyerProfile, bool>> complete)
    {
        return Expression.Lambda<Func<LawyerProfile, CompletionProjection>>(Expression.MemberInit(
            Expression.New(typeof(CompletionProjection)),
            Expression.Bind(typeof(CompletionProjection).GetProperty(nameof(CompletionProjection.Profile))!, complete.Parameters[0]),
            Expression.Bind(typeof(CompletionProjection).GetProperty(nameof(CompletionProjection.Complete))!, complete.Body)),
            complete.Parameters);
    }

    private void LogDuplicateOffices(int count)
    {
        if (count > 0)
        {
            DuplicatePrimaryOffices(logger, count);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Business export selected a deterministic primary office on {Count} rows with multiple active primary offices.")]
    private static partial void DuplicatePrimaryOffices(ILogger logger, int count);
}
