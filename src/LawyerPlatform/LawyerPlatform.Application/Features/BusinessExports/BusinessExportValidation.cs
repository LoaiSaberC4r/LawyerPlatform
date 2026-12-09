using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Application.Features.BusinessExports;

internal sealed class ExportLawyersValidator : AbstractValidator<ExportLawyersQuery>
{
    public ExportLawyersValidator() => RuleFor(q => q.Filters).NotNull().SetValidator(new LawyerExportFiltersValidator());
}

internal sealed class ExportClientsValidator : AbstractValidator<ExportClientsQuery>
{
    public ExportClientsValidator() => RuleFor(q => q.Filters).NotNull().SetValidator(new ClientExportFiltersValidator());
}

internal sealed class ExportConsultationsValidator : AbstractValidator<ExportConsultationsQuery>
{
    public ExportConsultationsValidator() => RuleFor(q => q.Filters).NotNull().SetValidator(new ConsultationExportFiltersValidator());
}

internal abstract class ExportFiltersValidator<T> : AbstractValidator<T> where T : BusinessExportFilters
{
    protected ExportFiltersValidator()
    {
        RuleFor(f => f.Format).Must(value => value is null || ParseFormat(value) is not null)
            .WithErrorCode("BusinessExport.InvalidFormat").WithMessage(_ => ErrorMessage.BusinessExportInvalidFormat);
    }

    internal static BusinessExportFormat? ParseFormat(string value)
        => value.Equals("xlsx", StringComparison.OrdinalIgnoreCase) ? BusinessExportFormat.Xlsx :
            value.Equals("csv", StringComparison.OrdinalIgnoreCase) ? BusinessExportFormat.Csv : null;

    protected void Check(string field, Func<T, bool> predicate, string? dateRange = null)
        => RuleFor(f => f).Must(predicate).OverridePropertyName(field)
            .WithErrorCode(dateRange ?? "BusinessExport.InvalidFilter")
            .WithMessage(_ => dateRange is null ? ErrorMessage.BusinessExportInvalidFilter : ErrorMessage.BusinessExportInvalidDateRange);

    protected void DateRange(string field, Func<T, DateOnly?> from, Func<T, DateOnly?> to)
        => Check(field, f => !(from(f) > to(f)), "BusinessExport.InvalidDateRange");

    protected static bool ValidText(string? value, int max = 200) => value is null || value.Trim().Length <= max;

    protected static bool ValidEnums<TEnum>(TEnum[]? values) where TEnum : struct, Enum
        => values is null || (values.Length <= 100 && values.All(Enum.IsDefined));

    protected static bool ValidLocation(IExportLocationFilters f)
        => f.GovernorateId is null or > 0 && f.CityId is null or > 0 && f.AreaId is null or > 0 &&
           (f.SpecializationIds is null || (f.SpecializationIds.Length <= 100 && f.SpecializationIds.All(id => id > 0)));

    protected static bool ValidPriceRange(decimal? from, decimal? to)
        => ValidPrice(from) && ValidPrice(to) && !(from > to);

    private static bool ValidPrice(decimal? value)
        => value is null || (value >= 0 && value <= LawyerConsultationSettings.MaximumConsultationPrice &&
                            decimal.Round(value.Value, 2) == value.Value);
}

internal sealed class LawyerExportFiltersValidator : ExportFiltersValidator<LawyerExportFilters>
{
    public LawyerExportFiltersValidator()
    {
        Check("searchText", f => ValidText(f.SearchText));
        Check("approvalStatuses", f => ValidEnums(f.ApprovalStatuses));
        Check("accountStatuses", f => ValidEnums(f.AccountStatuses));
        Check("locationAndSpecializations", ValidLocation);
        Check("experience", f => !(f.MinimumExperience < 0 || f.MaximumExperience < 0 || f.MinimumExperience > f.MaximumExperience));
        Check("consultationPrice", f => ValidPriceRange(f.MinimumConsultationPrice, f.MaximumConsultationPrice));
        DateRange("registrationDate", f => f.RegistrationDateFrom, f => f.RegistrationDateTo);
        DateRange("approvalDate", f => f.ApprovalDateFrom, f => f.ApprovalDateTo);
    }
}

internal sealed class ClientExportFiltersValidator : ExportFiltersValidator<ClientExportFilters>
{
    public ClientExportFiltersValidator()
    {
        Check("searchText", f => ValidText(f.SearchText));
        Check("accountStatuses", f => ValidEnums(f.AccountStatuses));
        Check("requestsCount", f => !(f.MinimumRequestsCount < 0 || f.MaximumRequestsCount < 0 || f.MinimumRequestsCount > f.MaximumRequestsCount));
        DateRange("registrationDate", f => f.RegistrationDateFrom, f => f.RegistrationDateTo);
        DateRange("lastRequestDate", f => f.LastRequestDateFrom, f => f.LastRequestDateTo);
    }
}

internal sealed class ConsultationExportFiltersValidator : ExportFiltersValidator<ConsultationExportFilters>
{
    public ConsultationExportFiltersValidator()
    {
        Check("referenceNumber", f => ValidText(f.ReferenceNumber, ConsultationRequest.MaximumReferenceNumberLength));
        Check("requesterSearchText", f => ValidText(f.RequesterSearchText));
        Check("lawyerId", f => f.LawyerId != Guid.Empty);
        Check("statuses", f => ValidEnums(f.Statuses));
        Check("requestSource", f => f.RequestSource is null || Enum.IsDefined(f.RequestSource.Value));
        Check("consultationType", f => f.ConsultationType is null || Enum.IsDefined(f.ConsultationType.Value));
        Check("locationAndSpecializations", ValidLocation);
        Check("consultationPrice", f => ValidPriceRange(f.MinimumConsultationPrice, f.MaximumConsultationPrice));
        DateRange("creationDate", f => f.CreationDateFrom, f => f.CreationDateTo);
        DateRange("appointmentDate", f => f.AppointmentDateFrom, f => f.AppointmentDateTo);
        DateRange("completionDate", f => f.CompletionDateFrom, f => f.CompletionDateTo);
    }
}

public static class BusinessExportErrors
{
    public static Error InvalidFormat => Error.Validation("BusinessExport.InvalidFormat", ErrorMessage.BusinessExportInvalidFormat);
    public static Error InvalidFilter => Error.Validation("BusinessExport.InvalidFilter", ErrorMessage.BusinessExportInvalidFilter);
    public static Error InvalidReference => Error.Validation("BusinessExport.InvalidReference", ErrorMessage.BusinessExportInvalidReference);
    public static Error InvalidLocationHierarchy => Error.Validation("BusinessExport.InvalidLocationHierarchy", ErrorMessage.BusinessExportInvalidLocationHierarchy);
    internal static Error Limit => Error.Validation("BusinessExport.RecordLimitExceeded", ErrorMessage.BusinessExportRecordLimit);
    internal static Error Busy => Error.RateLimit("BusinessExport.Busy", ErrorMessage.BusinessExportBusy, TimeSpan.FromSeconds(5));
    internal static Error Generation => Error.Infra("BusinessExport.GenerationFailed", ErrorMessage.BusinessExportGenerationFailed);
    internal static Error Audit => Error.Infra("BusinessExport.AuditFailed", ErrorMessage.BusinessExportAuditFailed);
}
