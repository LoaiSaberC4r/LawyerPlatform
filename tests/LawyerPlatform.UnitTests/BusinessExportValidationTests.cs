using FluentValidation;
using LawyerPlatform.Application.Features.BusinessExports;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using Xunit;

namespace LawyerPlatform.UnitTests;

public sealed class BusinessExportValidationTests
{
    private static readonly DateOnly Date = new(2026, 12, 7);

    [Theory]
    [InlineData(null, true)]
    [InlineData("XLSX", true)]
    [InlineData("csv", true)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("PDF", false)]
    public void FormatValidationAppliesToEveryReport(string? format, bool valid)
    {
        Assert.Equal(valid, new LawyerExportFiltersValidator().Validate(new LawyerExportFilters { Format = format }).IsValid);
        Assert.Equal(valid, new ClientExportFiltersValidator().Validate(new ClientExportFilters { Format = format }).IsValid);
        Assert.Equal(valid, new ConsultationExportFiltersValidator().Validate(new ConsultationExportFilters { Format = format }).IsValid);
    }

    [Fact]
    public void LawyerFiltersAcceptExplicitFalseAndDuplicatesAndRejectInvalidConstraints()
    {
        var validator = new LawyerExportFiltersValidator();
        var valid = new LawyerExportFilters
        {
            SearchText = "  " + new string('l', 200) + "  ",
            AccountStatuses = [AccountStatus.Active, AccountStatus.Active],
            SpecializationIds = [1, 1],
            ApprovalStatuses = [],
            OnlineConsultationEnabled = false,
            OnsiteConsultationEnabled = false,
            HasConsultationRequests = false,
            ProfileCompletionStatus = false,
            RegistrationDateTo = DateOnly.MaxValue,
            ApprovalDateFrom = Date
        };
        Assert.True(validator.Validate(valid).IsValid);
        AssertFields(validator, valid with
        {
            SearchText = new string('l', 201), ApprovalStatuses = [(LawyerApprovalStatus)200],
            AccountStatuses = new AccountStatus[101], GovernorateId = 0,
            RegistrationDateFrom = Date, RegistrationDateTo = Date.AddDays(-1),
            ApprovalDateTo = Date.AddDays(-1), MinimumExperience = 2, MaximumExperience = 1,
            MinimumConsultationPrice = 0.001m, MaximumConsultationPrice = LawyerConsultationSettings.MaximumConsultationPrice + 1
        }, "accountStatuses", "approvalDate", "approvalStatuses", "consultationPrice", "experience",
            "locationAndSpecializations", "registrationDate", "searchText");
    }

    [Fact]
    public void ClientFiltersValidateBothDateAndCountRanges()
    {
        var validator = new ClientExportFiltersValidator();
        Assert.True(validator.Validate(new ClientExportFilters { HasConsultationRequests = false, MaximumRequestsCount = 0 }).IsValid);
        AssertFields(validator, new ClientExportFilters
        {
            SearchText = new string('l', 201), AccountStatuses = [(AccountStatus)0],
            RegistrationDateFrom = Date, RegistrationDateTo = Date.AddDays(-1),
            LastRequestDateFrom = Date, LastRequestDateTo = Date.AddDays(-1),
            MinimumRequestsCount = -1
        }, "accountStatuses", "lastRequestDate", "registrationDate", "requestsCount", "searchText");
    }

    [Fact]
    public void ConsultationFiltersValidateSourceTypeReferenceAndAllBounds()
    {
        var validator = new ConsultationExportFiltersValidator();
        Assert.True(validator.Validate(new ConsultationExportFilters
        {
            ReferenceNumber = "  001  ", RequestSource = ExportRequestSource.Guest,
            ConsultationType = ConsultationType.Onsite, SpecializationIds = [1, 1],
            Statuses = [ConsultationRequestStatus.Approved, ConsultationRequestStatus.Rejected],
            CreationDateTo = DateOnly.MaxValue, CompletionDateFrom = DateOnly.MaxValue
        }).IsValid);
        AssertFields(validator, new ConsultationExportFilters
        {
            ReferenceNumber = new string('r', 33), RequesterSearchText = new string('r', 201),
            LawyerId = Guid.Empty, Statuses = [(ConsultationRequestStatus)0], RequestSource = (ExportRequestSource)0,
            ConsultationType = (ConsultationType)0, AreaId = -1, MinimumConsultationPrice = 10,
            MaximumConsultationPrice = 1, CreationDateFrom = Date, CreationDateTo = Date.AddDays(-1),
            AppointmentDateFrom = Date, AppointmentDateTo = Date.AddDays(-1),
            CompletionDateFrom = Date, CompletionDateTo = Date.AddDays(-1)
        }, "appointmentDate", "completionDate", "consultationPrice", "consultationType", "creationDate",
            "lawyerId", "locationAndSpecializations", "referenceNumber", "requestSource", "requesterSearchText", "statuses");
    }

    private static void AssertFields<T>(IValidator<T> validator, T filters, params string[] expected)
        => Assert.Equal(expected, validator.Validate(filters).Errors.Select(failure => failure.PropertyName).Order(StringComparer.Ordinal));
}
