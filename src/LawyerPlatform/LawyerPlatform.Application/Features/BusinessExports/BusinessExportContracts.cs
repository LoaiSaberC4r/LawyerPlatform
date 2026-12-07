using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;

namespace LawyerPlatform.Application.Features.BusinessExports;

public abstract record BusinessExportFilters
{
    public string? Format { get; init; }
}

public interface IExportLocationFilters
{
    int? GovernorateId { get; }
    int? CityId { get; }
    int? AreaId { get; }
    int[]? SpecializationIds { get; }
}

public sealed record LawyerExportFilters : BusinessExportFilters, IExportLocationFilters
{
    public string? SearchText { get; init; }
    public LawyerApprovalStatus[]? ApprovalStatuses { get; init; }
    public AccountStatus[]? AccountStatuses { get; init; }
    public int? GovernorateId { get; init; }
    public int? CityId { get; init; }
    public int? AreaId { get; init; }
    public int[]? SpecializationIds { get; init; }
    public DateOnly? RegistrationDateFrom { get; init; }
    public DateOnly? RegistrationDateTo { get; init; }
    public DateOnly? ApprovalDateFrom { get; init; }
    public DateOnly? ApprovalDateTo { get; init; }
    public int? MinimumExperience { get; init; }
    public int? MaximumExperience { get; init; }
    public bool? OnlineConsultationEnabled { get; init; }
    public bool? OnsiteConsultationEnabled { get; init; }
    public decimal? MinimumConsultationPrice { get; init; }
    public decimal? MaximumConsultationPrice { get; init; }
    public bool? ProfileCompletionStatus { get; init; }
    public bool? HasConsultationRequests { get; init; }
}

public sealed record ClientExportFilters : BusinessExportFilters
{
    public string? SearchText { get; init; }
    public AccountStatus[]? AccountStatuses { get; init; }
    public DateOnly? RegistrationDateFrom { get; init; }
    public DateOnly? RegistrationDateTo { get; init; }
    public bool? HasConsultationRequests { get; init; }
    public long? MinimumRequestsCount { get; init; }
    public long? MaximumRequestsCount { get; init; }
    public DateOnly? LastRequestDateFrom { get; init; }
    public DateOnly? LastRequestDateTo { get; init; }
}

public enum ExportRequestSource { Client = 1, Guest = 2 }

public sealed record ConsultationExportFilters : BusinessExportFilters, IExportLocationFilters
{
    public string? ReferenceNumber { get; init; }
    public string? RequesterSearchText { get; init; }
    public Guid? LawyerId { get; init; }
    public ConsultationRequestStatus[]? Statuses { get; init; }
    public ExportRequestSource? RequestSource { get; init; }
    public ConsultationType? ConsultationType { get; init; }
    public int? GovernorateId { get; init; }
    public int? CityId { get; init; }
    public int? AreaId { get; init; }
    public int[]? SpecializationIds { get; init; }
    public DateOnly? CreationDateFrom { get; init; }
    public DateOnly? CreationDateTo { get; init; }
    public DateOnly? AppointmentDateFrom { get; init; }
    public DateOnly? AppointmentDateTo { get; init; }
    public DateOnly? CompletionDateFrom { get; init; }
    public DateOnly? CompletionDateTo { get; init; }
    public decimal? MinimumConsultationPrice { get; init; }
    public decimal? MaximumConsultationPrice { get; init; }
}

public sealed record ExportLawyersQuery(LawyerExportFilters Filters) : IQuery<BusinessExportFile>, IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.Lawyers.View, Permissions.Lawyers.Export];
}

public sealed record ExportClientsQuery(ClientExportFilters Filters) : IQuery<BusinessExportFile>, IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.Clients.View, Permissions.Clients.Export];
}

public sealed record ExportConsultationsQuery(ConsultationExportFilters Filters) : IQuery<BusinessExportFile>, IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.Consultations.View, Permissions.Consultations.Export];
}

public enum BusinessExportFormat { Xlsx, Csv }
public sealed record BusinessExportFile(string FileName, string ContentType, byte[] Content, BusinessExportFormat Format)
{
    public const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string CsvContentType = "text/csv; charset=utf-8";
}

public sealed class BusinessExportOptions
{
    public const string SectionName = "BusinessExport";
    public int MaxRecords { get; init; } = 10_000;
    public int MaxConcurrentExports { get; init; } = 1;
}

public interface IBusinessExportDataReader
{
    Task<Error?> ValidateReferencesAsync(IExportLocationFilters filters, CancellationToken cancellationToken);

    Task<IReadOnlyList<LawyerExportRow>> ReadLawyersAsync(
        LawyerExportFilters filters, int limit, bool arabic, CancellationToken cancellationToken);
    Task<IReadOnlyList<ClientExportRow>> ReadClientsAsync(
        ClientExportFilters filters, int limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<ConsultationExportRow>> ReadConsultationsAsync(
        ConsultationExportFilters filters, int limit, bool arabic, CancellationToken cancellationToken);
}

public sealed record ExportRequestCounts(
    long Total, long New, long UnderReview, long Approved, long Rejected, long Completed, long Online, long Onsite);

public sealed record LawyerExportRow(
    string FullName, string? Email, string? PhoneNumber, string? ProfessionalTitle, string? RegistrationNumber,
    int? Experience, string Specializations, string? Biography, string? Governorate, string? City, string? Area,
    string? Address, string? OfficePhone, bool OnlineEnabled, bool OnsiteEnabled, decimal? Price,
    AccountStatus AccountStatus, LawyerApprovalStatus ApprovalStatus, DateTime CreatedOnUtc, DateTime? ApprovedOnUtc,
    DateTime? ModifiedOnUtc, bool ProfileComplete, ExportRequestCounts Counts);

public sealed record ClientExportRow(
    string FullName, string? Email, string? PhoneNumber, AccountStatus AccountStatus, DateTime CreatedOnUtc,
    DateTime? ModifiedOnUtc, ExportRequestCounts Counts, DateTime? FirstRequestOnUtc, DateTime? LastRequestOnUtc,
    long DistinctLawyers);

public sealed record ConsultationExportRow(
    string ReferenceNumber, ConsultationType Type, string? Specialization, ConsultationRequestStatus Status,
    ExportRequestSource Source, string? RequesterName, string? RequesterEmail, string? RequesterPhone,
    string? LawyerName, string? LawyerEmail, string? LawyerPhone, string? LawyerRegistrationNumber,
    string? Governorate, string? City, string? Area, decimal? Price, DateTime CreatedOnUtc, DateTime? AppointmentOnUtc,
    DateTime? UnderReviewOnUtc, DateTime? ApprovedOnUtc, DateTime? RejectedOnUtc, DateTime? CompletedOnUtc,
    DateTime? ModifiedOnUtc, DateTime? RespondedOnUtc, DateTime? DecidedOnUtc);

public enum ExportCellFormat { General, Text, Utc, TwoDecimals, Percentage }
public sealed record ExportColumn<T>(string Header, ExportCellFormat Format, Func<T, object?> Read, double Width = 22);
public sealed record ExportMetric(string Label, object? Value, ExportCellFormat Format = ExportCellFormat.General);
public sealed record ExportSheet<T>(
    string Title, string SummarySheetName, string DataSheetName, bool Arabic,
    IReadOnlyList<ExportColumn<T>> Columns, IReadOnlyList<ExportMetric> Summary, IReadOnlyList<T> Rows);

public interface IBusinessExportWriter
{
    byte[] Write<T>(ExportSheet<T> sheet, BusinessExportFormat format, CancellationToken cancellationToken);
}
