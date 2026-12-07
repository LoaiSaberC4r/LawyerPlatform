using System.Data.Common;
using System.Xml.Linq;
using BuildingBlock.Application.Abstraction.Media;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Application.Features.BusinessExports;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Clients;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.ReferenceData;
using LawyerPlatform.Infrastructure.BusinessExports;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace LawyerPlatform.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BusinessExportSqlServerTestGroup : ICollectionFixture<LawyerPlatformSqlServerFixture>
{
    public const string Name = "BusinessExportsSqlServer";
}

[Collection(BusinessExportSqlServerTestGroup.Name)]
[Trait("Category", "SqlServerIntegration")]
public sealed class BusinessExportSqlServerTests(LawyerPlatformSqlServerFixture fixture, ITestOutputHelper output)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Utc = new(2026, 12, 7, 23, 59, 59, DateTimeKind.Utc);
    private const int Location = 28112;
    private const int HistoricalSpecialization = 28113;
    private const int OtherLocation = 28212;

    [Fact]
    public async Task FiltersAndAggregatesStayBoundedAndHistoricalRelationshipsRespectSoftDelete()
    {
        await using var seed = fixture.CreateContext();
        var current = await SeedAsync(seed);
        var commands = new ExportCommandInterceptor();
        await using var db = new LawyerPlatformDbContext(new DbContextOptionsBuilder<LawyerPlatformDbContext>()
            .UseSqlServer(fixture.ConnectionString).AddInterceptors(commands).Options);
        var reader = new BusinessExportDataReader(db, new DocumentPolicy(["IdentityVerification"]),
            NullLogger<BusinessExportDataReader>.Instance);
        var date = DateOnly.FromDateTime(Utc);

        var lawyers = new LawyerExportFilters
        {
            SearchText = " Export SQL case ",
            AccountStatuses = [AccountStatus.Active, AccountStatus.Suspended, AccountStatus.Suspended],
            ApprovalStatuses = [LawyerApprovalStatus.Draft, LawyerApprovalStatus.Approved],
            RegistrationDateFrom = date,
            RegistrationDateTo = date,
            ApprovalDateFrom = date,
            ApprovalDateTo = date,
            GovernorateId = Location,
            AreaId = Location,
            CityId = Location,
            SpecializationIds = [HistoricalSpecialization, HistoricalSpecialization],
            MinimumExperience = 5,
            MaximumExperience = 5,
            OnlineConsultationEnabled = true,
            OnsiteConsultationEnabled = false,
            MinimumConsultationPrice = 30,
            MaximumConsultationPrice = 30,
            ProfileCompletionStatus = true,
            HasConsultationRequests = true
        };
        Assert.Null(await reader.ValidateReferencesAsync(lawyers, Ct));
        Assert.Equal("BusinessExport.InvalidLocationHierarchy", (await reader.ValidateReferencesAsync(
            lawyers with { GovernorateId = int.MaxValue }, Ct))?.Code);
        Assert.Equal("BusinessExport.InvalidReference", (await reader.ValidateReferencesAsync(
            lawyers with { SpecializationIds = [int.MaxValue] }, Ct))?.Code);
        commands.Sql.Clear();
        var lawyer = Assert.Single(await reader.ReadLawyersAsync(lawyers, 1, false, Ct));
        Assert.Equal("Export SQL case complete", lawyer.FullName);
        Assert.Equal(AccountStatus.Suspended, lawyer.AccountStatus);
        Assert.Equal(LawyerApprovalStatus.Approved, lawyer.ApprovalStatus);
        Assert.Equal("Export SQL Historical; Export SQL Specialization", lawyer.Specializations);
        Assert.Equal(2, lawyer.Counts.Total);
        Assert.Equal(1, lawyer.Counts.Completed);
        Assert.Equal(1, lawyer.Counts.New);
        Assert.Equal(1, lawyer.Counts.Onsite);
        await CheckCommandAndPlan(commands, "Lawyers");

        var incomplete = Assert.Single(await reader.ReadLawyersAsync(new LawyerExportFilters
        {
            SearchText = "Export SQL case", ProfileCompletionStatus = false,
            OnlineConsultationEnabled = false, HasConsultationRequests = false
        }, 1, true, Ct));
        Assert.Equal("Export SQL case incomplete", incomplete.FullName);
        Assert.False(incomplete.ProfileComplete);
        Assert.Null(incomplete.Price);
        Assert.Equal(0, incomplete.Counts.Total);
        Assert.Empty(await reader.ReadLawyersAsync(lawyers with { ApprovalDateFrom = date.AddDays(1), ApprovalDateTo = DateOnly.MaxValue }, 1, true, Ct));

        var clients = new ClientExportFilters
        {
            SearchText = "Export SQL client",
            AccountStatuses = [AccountStatus.Active, AccountStatus.Inactive],
            RegistrationDateFrom = date,
            RegistrationDateTo = date,
            HasConsultationRequests = true,
            MinimumRequestsCount = 2,
            MaximumRequestsCount = 2,
            LastRequestDateFrom = date,
            LastRequestDateTo = date
        };
        commands.Sql.Clear();
        var client = Assert.Single(await reader.ReadClientsAsync(clients, 1, Ct));
        Assert.Equal("Export SQL client registered", client.FullName);
        Assert.Equal(2, client.Counts.Total);
        Assert.Equal(2, client.DistinctLawyers);
        Assert.Equal(Utc, client.LastRequestOnUtc);
        Assert.Equal(Utc.AddDays(-2), client.FirstRequestOnUtc);
        await CheckCommandAndPlan(commands, "Clients");
        var emptyClient = Assert.Single(await reader.ReadClientsAsync(new ClientExportFilters
        {
            SearchText = clients.SearchText, MinimumRequestsCount = 0, MaximumRequestsCount = 0, HasConsultationRequests = false
        }, 1, Ct));
        Assert.Null(emptyClient.LastRequestOnUtc);
        Assert.Equal(0, emptyClient.DistinctLawyers);
        Assert.Empty(await reader.ReadClientsAsync(clients with { RegistrationDateFrom = date.AddDays(1), RegistrationDateTo = null }, 1, Ct));

        var consultations = new ConsultationExportFilters
        {
            ReferenceNumber = "  000AVKEXP001  ",
            RequesterSearchText = "registered",
            LawyerId = current.Id,
            RequestSource = ExportRequestSource.Client,
            Statuses = [ConsultationRequestStatus.Completed, ConsultationRequestStatus.Rejected],
            ConsultationType = ConsultationType.Online,
            SpecializationIds = [HistoricalSpecialization],
            GovernorateId = Location,
            CityId = Location,
            AreaId = Location,
            CreationDateFrom = date,
            CreationDateTo = date,
            AppointmentDateFrom = date.AddDays(1),
            AppointmentDateTo = date.AddDays(1),
            CompletionDateFrom = date.AddDays(1),
            CompletionDateTo = date.AddDays(1),
            MinimumConsultationPrice = 12.34m,
            MaximumConsultationPrice = 12.34m
        };
        commands.Sql.Clear();
        var completed = Assert.Single(await reader.ReadConsultationsAsync(consultations, 1, true, Ct));
        Assert.Equal(12.34m, completed.Price);
        Assert.Equal("تخصص تصدير تاريخي", completed.Specialization);
        Assert.Null(completed.UnderReviewOnUtc);
        Assert.Equal(Utc.AddHours(1), completed.RespondedOnUtc);
        Assert.Equal(completed.RespondedOnUtc, completed.ApprovedOnUtc);
        Assert.Equal(Utc.AddHours(2), completed.CompletedOnUtc);
        await CheckCommandAndPlan(commands, "Consultations");

        var history = Assert.Single(await reader.ReadConsultationsAsync(new ConsultationExportFilters
        {
            ReferenceNumber = "000AVKEXP003"
        }, 1, false, Ct));
        Assert.Equal(ExportRequestSource.Client, history.Source);
        Assert.Null(history.RequesterName);
        Assert.Null(history.RequesterEmail);
        Assert.Null(history.RequesterPhone);
        Assert.Null(history.LawyerName);
        Assert.Null(history.LawyerEmail);
        Assert.Null(history.LawyerPhone);
        Assert.Null(history.Governorate);
        Assert.Empty(await reader.ReadConsultationsAsync(new ConsultationExportFilters
        {
            ReferenceNumber = history.ReferenceNumber, RequesterSearchText = "Export SQL client deleted"
        }, 1, false, Ct));
        Assert.Empty(await reader.ReadConsultationsAsync(new ConsultationExportFilters
        {
            ReferenceNumber = history.ReferenceNumber, GovernorateId = Location
        }, 1, false, Ct));

        var rejected = Assert.Single(await reader.ReadConsultationsAsync(new ConsultationExportFilters
        {
            ReferenceNumber = "000AVKEXP004"
        }, 1, false, Ct));
        Assert.Equal(ConsultationRequestStatus.Rejected, rejected.Status);
        Assert.Equal(Utc.AddDays(-2).AddHours(1), rejected.UnderReviewOnUtc);
        Assert.Equal(rejected.UnderReviewOnUtc, rejected.RespondedOnUtc);
        Assert.Equal(Utc.AddDays(-2).AddHours(2), rejected.RejectedOnUtc);
        Assert.Equal(rejected.RejectedOnUtc, rejected.DecidedOnUtc);
        Assert.Null(rejected.CompletedOnUtc);

        var sameDay = new ConsultationExportFilters { LawyerId = current.Id, CreationDateFrom = date, CreationDateTo = date };
        var sortedReferences = await db.ConsultationRequests.Where(request => request.LawyerProfileId == current.Id)
            .OrderByDescending(request => request.CreatedOnUtc).ThenBy(request => request.Id)
            .Select(request => request.ReferenceNumber).ToListAsync(Ct);
        Assert.Equal(sortedReferences, (await reader.ReadConsultationsAsync(sameDay, 2, false, Ct)).Select(row => row.ReferenceNumber));
        Assert.Equal(sortedReferences[0],
            Assert.Single(await reader.ReadConsultationsAsync(sameDay, 1, false, Ct)).ReferenceNumber);

        var guest = Assert.Single(await reader.ReadConsultationsAsync(new ConsultationExportFilters
        {
            RequesterSearchText = "Export SQL guest", RequestSource = ExportRequestSource.Guest
        }, 1, false, Ct));
        Assert.Equal("Export SQL guest", guest.RequesterName);
        Assert.Null(guest.Price);
        Assert.Empty(await reader.ReadConsultationsAsync(new ConsultationExportFilters
        {
            ReferenceNumber = guest.ReferenceNumber, MinimumConsultationPrice = 0
        }, 1, false, Ct));
        Assert.Equal(2, (await reader.ReadClientsAsync(new ClientExportFilters { SearchText = clients.SearchText },
            2, Ct)).Count);
        Assert.Empty(await reader.ReadClientsAsync(new ClientExportFilters { SearchText = "%_[" }, 2, Ct));
        await CheckEachFilter(reader, date);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    private static async Task CheckEachFilter(BusinessExportDataReader reader, DateOnly date)
    {
        var previous = date.AddDays(-1);
        var next = date.AddDays(1);
        var later = next.AddDays(1);
        var lawyer = new LawyerExportFilters { SearchText = "Export SQL case complete" };
        LawyerExportFilters[] lawyerMismatches =
        [
            lawyer with { SearchText = "Export SQL absent" },
            lawyer with { ApprovalStatuses = [LawyerApprovalStatus.PendingApproval] },
            lawyer with { AccountStatuses = [AccountStatus.Inactive] },
            lawyer with { GovernorateId = OtherLocation },
            lawyer with { CityId = OtherLocation },
            lawyer with { AreaId = OtherLocation },
            lawyer with { SpecializationIds = [OtherLocation] },
            lawyer with { RegistrationDateFrom = next },
            lawyer with { RegistrationDateTo = previous },
            lawyer with { ApprovalDateFrom = next },
            lawyer with { ApprovalDateTo = previous },
            lawyer with { MinimumExperience = 6 },
            lawyer with { MaximumExperience = 4 },
            lawyer with { OnlineConsultationEnabled = false },
            lawyer with { OnsiteConsultationEnabled = true },
            lawyer with { MinimumConsultationPrice = 31 },
            lawyer with { MaximumConsultationPrice = 29 },
            lawyer with { ProfileCompletionStatus = false },
            lawyer with { HasConsultationRequests = false }
        ];
        Assert.Single(await reader.ReadLawyersAsync(lawyer, 2, false, Ct));
        foreach (var mismatch in lawyerMismatches)
        {
            Assert.Empty(await reader.ReadLawyersAsync(mismatch, 2, false, Ct));
        }

        var client = new ClientExportFilters { SearchText = "Export SQL client registered" };
        ClientExportFilters[] clientMismatches =
        [
            client with { SearchText = "Export SQL absent" },
            client with { AccountStatuses = [AccountStatus.Inactive] },
            client with { RegistrationDateFrom = next },
            client with { RegistrationDateTo = previous },
            client with { HasConsultationRequests = false },
            client with { MinimumRequestsCount = 3 },
            client with { MaximumRequestsCount = 1 },
            client with { LastRequestDateFrom = next },
            client with { LastRequestDateTo = previous }
        ];
        Assert.Single(await reader.ReadClientsAsync(client, 2, Ct));
        foreach (var mismatch in clientMismatches)
        {
            Assert.Empty(await reader.ReadClientsAsync(mismatch, 2, Ct));
        }

        var consultation = new ConsultationExportFilters { ReferenceNumber = "000AVKEXP001" };
        ConsultationExportFilters[] consultationMismatches =
        [
            consultation with { ReferenceNumber = "000AVKEXP0010" },
            consultation with { RequesterSearchText = "Export SQL absent" },
            consultation with { LawyerId = Guid.NewGuid() },
            consultation with { Statuses = [ConsultationRequestStatus.New] },
            consultation with { RequestSource = ExportRequestSource.Guest },
            consultation with { ConsultationType = ConsultationType.Onsite },
            consultation with { SpecializationIds = [OtherLocation] },
            consultation with { GovernorateId = OtherLocation },
            consultation with { CityId = OtherLocation },
            consultation with { AreaId = OtherLocation },
            consultation with { CreationDateFrom = next },
            consultation with { CreationDateTo = previous },
            consultation with { AppointmentDateFrom = later },
            consultation with { AppointmentDateTo = date },
            consultation with { CompletionDateFrom = later },
            consultation with { CompletionDateTo = date },
            consultation with { MinimumConsultationPrice = 13 },
            consultation with { MaximumConsultationPrice = 12 }
        ];
        Assert.Single(await reader.ReadConsultationsAsync(consultation, 2, false, Ct));
        foreach (var mismatch in consultationMismatches)
        {
            Assert.Empty(await reader.ReadConsultationsAsync(mismatch, 2, false, Ct));
        }
    }

    [Fact]
    public async Task CompletenessMatchesOrdinalCaseAndUnicodeWhitespaceBeforeLimit()
    {
        await using var db = fixture.CreateContext();
        const int location = 28114;
        AddLocation(db, location, "parity");
        var valid = CreateLawyer(10, "Export parity valid", location, "rÉsumé𐐨", Utc.AddDays(-2));
        var wrongAccent = CreateLawyer(11, "Export parity accent", location, "rEsume𐐨", Utc);
        var trailingSpace = CreateLawyer(12, "Export parity trailing", location, "rÉsumé𐐨", Utc.AddHours(1));
        var whitespace = CreateLawyer(13, "Export parity whitespace", location, "rÉsumé𐐨", Utc.AddHours(2));
        var missing = CreateLawyer(14, "Export parity missing", location, null, Utc.AddHours(3));
        var deletedDocument = CreateLawyer(15, "Export parity removed", location, "rÉsumé𐐨", Utc.AddHours(4));
        var inactiveSpec = CreateLawyer(16, "Export parity inactive spec", location, "rÉsumé𐐨", Utc.AddHours(5));
        var mismatchedOffice = CreateLawyer(17, "Export parity mismatched office", location, "rÉsumé𐐨", Utc.AddHours(6));
        AddLocation(db, location + 1, "parity alternate");
        var archivedSpec = LegalSpecialization.Create(location + 2, "تخصص غير نشط للتصدير", "Inactive export specialization", 1).Value;
        Assert.True(archivedSpec.Deactivate().IsSuccess);
        db.Add(archivedSpec);
        Assert.True(inactiveSpec.ReplaceSpecializations([archivedSpec.Id]).IsSuccess);
        Assert.True(mismatchedOffice.UpsertPrimaryOffice(location, location + 1, location, "Mismatch", null).IsSuccess);
        deletedDocument.Documents.Single().IsDeleted = true;
        db.AddRange(valid, wrongAccent, trailingSpace, whitespace, missing, deletedDocument, inactiveSpec, mismatchedOffice);
        await db.SaveChangesAsync(Ct);

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE LawyerDocuments SET DocumentType = {"rÉsumé𐐨 "} WHERE Id = {trailingSpace.Documents.Single().Id}", Ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE LawyerProfiles SET ProfessionalTitle = {" \t\u00A0\u2003\u0085\u3000"} WHERE Id = {whitespace.Id}", Ct);

        var policy = new DocumentPolicy(["RÉSUMÉ𐐀"]);
        var reader = new BusinessExportDataReader(db, policy, NullLogger<BusinessExportDataReader>.Instance);
        var filter = new LawyerExportFilters { SearchText = "Export parity", ProfileCompletionStatus = true };
        Assert.Equal(valid.FullName, (Assert.Single(await reader.ReadLawyersAsync(filter, 1, false, Ct))).FullName);
        var incomplete = await reader.ReadLawyersAsync(filter with { ProfileCompletionStatus = false }, 20, false, Ct);
        Assert.Equal(7, incomplete.Count);
        Assert.All(incomplete, row => Assert.False(row.ProfileComplete));
        var displayed = await reader.ReadLawyersAsync(filter with { ProfileCompletionStatus = null }, 20, false, Ct);
        var inputs = await db.LawyerProfiles.AsNoTracking().Where(profile => profile.FullName.StartsWith("Export parity"))
            .Select(profile => new
            {
                profile.FullName, profile.ApprovalStatus, profile.ProfessionalTitle, profile.YearsOfExperience,
                profile.ProfessionalRegistrationNumber,
                OfficeMatches = profile.Id != mismatchedOffice.Id,
                SpecializationMatches = profile.Specializations.Any(assigned => assigned.LegalSpecialization.IsActive),
                Documents = profile.Documents.Select(document => document.DocumentType).ToArray()
            }).ToListAsync(Ct);
        Assert.Equal(8, inputs.Count);
        foreach (var input in inputs)
        {
            var expected = LawyerProfileCompletionCalculator.Calculate(input.ApprovalStatus, input.FullName,
                input.ProfessionalTitle, input.YearsOfExperience, input.ProfessionalRegistrationNumber,
                input.OfficeMatches, input.SpecializationMatches, input.Documents, true, policy).ProfileIsComplete;
            Assert.Equal(expected, Assert.Single(displayed, row => row.FullName == input.FullName).ProfileComplete);
        }
        var noPolicy = new BusinessExportDataReader(db, new DocumentPolicy([]), NullLogger<BusinessExportDataReader>.Instance);
        Assert.Empty(await noPolicy.ReadLawyersAsync(filter, 1, false, Ct));
        Assert.False(Assert.Single(await noPolicy.ReadLawyersAsync(filter with
        {
            SearchText = valid.FullName, ProfileCompletionStatus = null
        }, 1, false, Ct)).ProfileComplete);
    }

    private async Task CheckCommandAndPlan(ExportCommandInterceptor commands, string dataset)
    {
        var (sql, parameters) = Assert.Single(commands.Sql);
        Assert.Contains("BusinessExport." + dataset, sql, StringComparison.Ordinal);
        Assert.Contains("TOP(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("[StorageKey]", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("[Description]", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("[PasswordHash]", sql, StringComparison.OrdinalIgnoreCase);

        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SET STATISTICS XML ON;\n" + sql + "\nSET STATISTICS XML OFF;";
        command.Parameters.AddRange(parameters);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.NextResultAsync(Ct));
        Assert.True(await reader.ReadAsync(Ct));
        var plan = XDocument.Parse(reader.GetString(0));
        var ns = plan.Root!.Name.Namespace;
        Assert.Contains(plan.Descendants(ns + "RelOp"), item => (string?)item.Attribute("PhysicalOp") == "Top");
        Assert.NotEmpty(plan.Descendants(ns + "RunTimeCountersPerThread"));
        var indexes = plan.Descendants(ns + "Object").Attributes("Index").Select(attribute => attribute.Value).Distinct();
        output.WriteLine($"{dataset} actual plan indexes: {string.Join(", ", indexes)}");
    }

    private static async Task<LawyerProfile> SeedAsync(LawyerPlatformDbContext db)
    {
        AddLocation(db, Location, "SQL");
        AddLocation(db, OtherLocation, "SQL alternate");
        var historical = LegalSpecialization.Create(HistoricalSpecialization, "تخصص تصدير تاريخي", "Export SQL Historical", 0).Value;
        Assert.True(historical.Deactivate().IsSuccess);
        db.Add(historical);
        var lawyer = CreateLawyer(1, "Export SQL case complete", Location, "IDENTITYverification", Utc);
        var missing = CreateLawyer(2, "Export SQL case incomplete", null, null, Utc.AddDays(1));
        var deletedLawyer = CreateLawyer(3, "Export SQL case deleted", Location, "IdentityVerification", Utc.AddDays(1));
        deletedLawyer.IsDeleted = true;
        Assert.True(lawyer.ReplaceSpecializations([Location, HistoricalSpecialization]).IsSuccess);
        Assert.True(lawyer.SubmitForApproval(lawyer.UserAccountId, true, true, Utc).IsSuccess);
        Assert.True(lawyer.Approve(lawyer.UserAccountId, true, Utc).IsSuccess);
        Assert.True(lawyer.UserAccount.Suspend(Utc).IsSuccess);
        var settings = LawyerConsultationSettings.Create(lawyer.Id, 30m,
            [new LawyerAvailabilityPeriod(ConsultationType.Online, DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(10, 0))], Utc).Value;
        var client = CreateClient(4, "Export SQL client registered");
        var empty = CreateClient(5, "Export SQL client empty");
        var deletedClient = CreateClient(6, "Export SQL client deleted");
        deletedClient.IsDeleted = true;
        var newest = ConsultationRequest.CreateForClient("000AVKEXP001", client.Id, lawyer.Id,
            ConsultationType.Online, HistoricalSpecialization, "Synthetic private description", Utc.AddHours(3), Utc, 12.34m).Value;
        Assert.True(newest.ChangeStatus(ConsultationRequestStatus.Approved, lawyer.UserAccountId, null, Utc.AddHours(1)).IsSuccess);
        Assert.True(newest.ChangeStatus(ConsultationRequestStatus.Completed, lawyer.UserAccountId, null, Utc.AddHours(2)).IsSuccess);
        var guest = ConsultationRequest.CreateForGuest("000AVKEXP002", "Export SQL guest", client.UserAccount.PhoneNumber,
            client.UserAccount.Email, lawyer.Id, ConsultationType.Onsite, null, "Synthetic private description", null, Utc).Value;
        var old = ConsultationRequest.CreateForClient("000AVKEXP003", deletedClient.Id, deletedLawyer.Id,
            ConsultationType.Onsite, null, "Synthetic private description", null, Utc.AddDays(-3)).Value;
        var linked = ConsultationRequest.CreateForClient("000AVKEXP004", client.Id, deletedLawyer.Id,
            ConsultationType.Onsite, null, "Synthetic private description", null, Utc.AddDays(-2)).Value;
        Assert.True(linked.ChangeStatus(ConsultationRequestStatus.UnderReview, lawyer.UserAccountId, null, Utc.AddDays(-2).AddHours(1)).IsSuccess);
        Assert.True(linked.ChangeStatus(ConsultationRequestStatus.Rejected, lawyer.UserAccountId, "Synthetic reason",
            Utc.AddDays(-2).AddHours(2)).IsSuccess);
        db.AddRange(lawyer, missing, deletedLawyer, client, empty, deletedClient, newest, guest, old, linked, settings);
        await db.SaveChangesAsync(Ct);
        return lawyer;
    }

    private static void AddLocation(LawyerPlatformDbContext db, int id, string label)
        => db.AddRange(
            Governorate.Create(id, $"محافظة تصدير {id}", $"Export {label} Governorate", 1).Value,
            City.Create(id, id, $"مدينة تصدير {id}", $"Export {label} City", 1).Value,
            Area.Create(id, id, $"منطقة تصدير {id}", $"Export {label} Area", 1).Value,
            LegalSpecialization.Create(id, $"تخصص تصدير {id}", $"Export {label} Specialization", 2).Value);

    private static LawyerProfile CreateLawyer(int number, string name, int? location, string? documentType, DateTime created)
    {
        var email = $"export-sql-lawyer{number}@example.test";
        var account = UserAccount.CreateLawyer($"export.sql.lawyer{number}", $"EXPORT.SQL.LAWYER{number}", email,
            email.ToUpperInvariant(), $"01127453{number:D3}", "synthetic-hash", Utc).Value;
        var profile = LawyerProfile.Create(account, name).Value;
        profile.CreatedOnUtc = created;
        Assert.True(profile.UpdateProfessionalProfile(name, "Attorney", null, 5, $"0001-{number}").IsSuccess);
        if (location is { } id)
        {
            Assert.True(profile.UpsertPrimaryOffice(id, id, id, "Synthetic address", "+201234").IsSuccess);
            Assert.True(profile.ReplaceSpecializations([id]).IsSuccess);
        }

        if (documentType is not null)
        {
            Assert.True(profile.AddDocument(documentType, $"test/{Guid.NewGuid():N}.pdf", "test.pdf",
                "application/pdf", 10, Utc).IsSuccess);
        }
        return profile;
    }

    private static ClientProfile CreateClient(int number, string name)
    {
        var email = $"export-sql-client{number}@example.test";
        var account = UserAccount.CreateClient($"export.sql.client{number}", $"EXPORT.SQL.CLIENT{number}", email,
            email.ToUpperInvariant(), $"01027453{number:D3}", "synthetic-hash", Utc).Value;
        var profile = ClientProfile.Create(account, name).Value;
        profile.CreatedOnUtc = Utc;
        return profile;
    }

    private sealed class DocumentPolicy(IReadOnlyList<string> required) : ILawyerDocumentPolicy
    {
        public IReadOnlyList<string> RequiredDocumentTypes => required;
        public Task<Result> ValidateAsync(string documentType, MediaUpload upload, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class ExportCommandInterceptor : DbCommandInterceptor
    {
        public List<(string Text, SqlParameter[] Parameters)> Sql { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Sql.Add((command.CommandText, command.Parameters.Cast<SqlParameter>()
                .Select(parameter => (SqlParameter)((ICloneable)parameter).Clone()).ToArray()));
            return ValueTask.FromResult(result);
        }
    }
}

public sealed class BusinessExportSqliteTests
{
    [Fact]
    public async Task ExportQueriesTranslateInTheExistingSqliteTestHost()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        await using var db = new LawyerPlatformDbContext(new DbContextOptionsBuilder<LawyerPlatformDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var reader = new BusinessExportDataReader(db, new TestPolicy(), NullLogger<BusinessExportDataReader>.Instance);
        Assert.Empty(await reader.ReadLawyersAsync(new LawyerExportFilters { ProfileCompletionStatus = true }, 2, false, ct));
        Assert.Empty(await reader.ReadClientsAsync(new ClientExportFilters { MinimumRequestsCount = 1 }, 2, ct));
        Assert.Empty(await reader.ReadConsultationsAsync(new ConsultationExportFilters { MinimumConsultationPrice = 1 }, 2, false, ct));
    }

    private sealed class TestPolicy : ILawyerDocumentPolicy
    {
        public IReadOnlyList<string> RequiredDocumentTypes => ["IdentityVerification"];
        public Task<Result> ValidateAsync(string documentType, MediaUpload upload, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
