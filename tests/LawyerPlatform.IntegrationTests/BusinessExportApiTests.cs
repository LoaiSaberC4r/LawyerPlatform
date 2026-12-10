using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.BusinessExports;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Clients;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure;
using LawyerPlatform.Infrastructure.Persistence;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace LawyerPlatform.IntegrationTests;

[Collection(BusinessExportSqlServerTestGroup.Name)]
[Trait("Category", "SqlServerIntegration")]
public sealed class BusinessExportApiTests(LawyerPlatformSqlServerFixture fixture)
{
    private const string Base = "/api/v1/admin/";
    private static readonly string[] Endpoints = ["lawyers/export", "clients/export", "consultation-requests/export"];
    private static readonly string[] View = [Permissions.Lawyers.View, Permissions.Clients.View, Permissions.Consultations.View];
    private static readonly string[] Export = [Permissions.Lawyers.Export, Permissions.Clients.Export, Permissions.Consultations.Export];
    private static readonly string[] Formats = ["csv", "xlsx"];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("http", "Development", "xlsx", "ar")]
    [InlineData("http", "Development", "csv", "en")]
    [InlineData("http", "Production", "xlsx", "ar")]
    [InlineData("http", "Production", "csv", "en")]
    [InlineData("https", "Development", "xlsx", "en")]
    [InlineData("https", "Development", "csv", "ar")]
    [InlineData("https", "Production", "xlsx", "en")]
    [InlineData("https", "Production", "csv", "ar")]
    public async Task DownloadsPreserveFiltersPrivacyAndAuthorizationAcrossSchemes(
        string scheme, string environment, string format, string language)
    {
        var logs = new RequestLogSink();
        using var logger = new LoggerConfiguration().WriteTo.Sink(logs).CreateLogger();
        await using var custom = Factory();
        await using var factory = custom.WithWebHostBuilder(builder => builder
            .UseEnvironment(environment)
            .ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Logging:Requests:IncludeQueryString"] = "true" }))
            .ConfigureTestServices(services => services.Configure<Serilog.AspNetCore.RequestLoggingOptions>(
                options => options.Logger = logger)));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"{scheme}://localhost"),
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        await factory.Services.SynchronizePermissionCatalogAsync(Ct);
        var actors = await SeedActors(factory.Services);

        await using var db = fixture.CreateContext();
        var rows = await SeedTransportRowsAsync(db);
        var excel = format == "xlsx";
        var sizeHeader = excel ? "X-Excel-Size" : "X-Csv-Size";
        var fileHeader = excel ? "X-Excel-File-Name" : "X-Csv-File-Name";
        var reports = new[]
        {
            (Endpoint: Endpoints[0], Permission: Export[0], File: "Lawyers", Filter: "searchText",
                FirstColumn: language == "ar" ? "الاسم بالكامل" : "Full Name", FirstValue: rows.LawyerName),
            (Endpoint: Endpoints[1], Permission: Export[1], File: "Clients", Filter: "searchText",
                FirstColumn: language == "ar" ? "الاسم بالكامل" : "Full Name", FirstValue: rows.ClientName),
            (Endpoint: Endpoints[2], Permission: Export[2], File: "Consultation_Requests", Filter: "requesterSearchText",
                FirstColumn: language == "ar" ? "الرقم المرجعي للطلب" : "Reference Number", FirstValue: rows.Reference)
        };

        foreach (var report in reports)
        {
            var endpoint = $"{report.Endpoint}?format={format}&{report.Filter}={Uri.EscapeDataString(rows.Email)}";
            if (scheme == "http")
            {
                await Expect(client, null, endpoint, HttpStatusCode.Unauthorized);
                await Expect(client, "invalid-bearer", endpoint, HttpStatusCode.Unauthorized);
                await Expect(client, actors.ViewOnly, endpoint, HttpStatusCode.Forbidden);
                await Expect(client, actors.ExportOnly, endpoint, HttpStatusCode.Forbidden);
            }

            PhaseOneTestHelpers.UseToken(client, actors.Both);
            using var response = await client.GetAsync(Base + endpoint, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK,
                $"{scheme} {environment} {report.Endpoint} returned {response.StatusCode}");
            Assert.Null(response.Headers.Location);
            Assert.True(response.Headers.CacheControl is { NoStore: true, Private: true });
            Assert.Equal(excel ? BusinessExportFile.ExcelContentType : "text/csv", response.Content.Headers.ContentType?.MediaType);
            var disposition = response.Content.Headers.ContentDisposition;
            Assert.NotNull(disposition);
            Assert.Equal("attachment", disposition.DispositionType);
            var name = Assert.Single(response.Headers.GetValues(fileHeader));
            Assert.Matches($@"^Avokatoo_{report.File}_[0-9]{{8}}_[0-9]{{6}}Z\.{format}$", name);
            Assert.Equal(name, disposition.FileNameStar ?? disposition.FileName?.Trim('"'));
            var bytes = await response.Content.ReadAsByteArrayAsync(Ct);
            Assert.Equal(bytes.LongLength, response.Content.Headers.ContentLength);
            Assert.Equal(bytes.LongLength.ToString(CultureInfo.InvariantCulture), Assert.Single(response.Headers.GetValues(sizeHeader)));
            AssertReportContents(bytes, excel, report.FirstColumn, report.FirstValue);

            var audit = await db.AdministrativeAuditLogs.AsNoTracking().SingleAsync(log =>
                log.ActorUserId == actors.BothId && log.Action == report.Permission, Ct);
            Assert.DoesNotContain(rows.Email, audit.NewValues!, StringComparison.OrdinalIgnoreCase);
            using var auditJson = JsonDocument.Parse(audit.NewValues!);
            Assert.Equal(1, auditJson.RootElement.GetProperty("rowCount").GetInt32());
            Assert.Contains(auditJson.RootElement.GetProperty("appliedFilters").EnumerateArray(),
                filter => string.Equals(report.Filter, filter.GetString(), StringComparison.OrdinalIgnoreCase));

            var completed = Assert.Single(logs.Events, entry =>
                entry.Properties.TryGetValue("RequestPath", out var path) && path.ToString().Contains(Base + report.Endpoint, StringComparison.Ordinal) &&
                entry.Properties.TryGetValue("StatusCode", out var status) && status.ToString() == "200");
            Assert.All(completed.Properties.Values, value =>
                Assert.DoesNotContain(rows.Email, value.ToString(), StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(Uri.EscapeDataString(rows.Email), completed.RenderMessage(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void AssertReportContents(byte[] bytes, bool excel, string firstColumn, string firstValue)
    {
        if (excel)
        {
            using var stream = new MemoryStream(bytes);
            using var workbook = new XLWorkbook(stream);
            var data = workbook.Worksheet(2);
            Assert.Equal(firstColumn, data.Cell(3, 1).GetString());
            Assert.Equal(firstValue, data.Cell(4, 1).GetString());
            Assert.Equal(4, data.LastRowUsed()!.RowNumber());
            return;
        }

        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8);
        Assert.StartsWith($"\"{firstColumn}\",", reader.ReadLine(), StringComparison.Ordinal);
        Assert.StartsWith($"\"{firstValue}\",", reader.ReadLine(), StringComparison.Ordinal);
        Assert.Null(reader.ReadLine());
    }

    private static async Task<(string Email, string LawyerName, string ClientName, string Reference)> SeedTransportRowsAsync(
        LawyerPlatformDbContext db)
    {
        var suffix = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..10];
        var now = DateTime.UtcNow;
        var email = $"transport+{suffix}@example.test";
        var lawyerName = "Matched lawyer " + suffix;
        var clientName = "Matched client " + suffix;
        var reference = "HTTP-" + suffix;
        string Phone() => "011" + Random.Shared.Next(10_000_000, 100_000_000).ToString(CultureInfo.InvariantCulture);

        var lawyer = LawyerProfile.Create(UserAccount.CreateLawyer("transport.lawyer." + suffix,
            "TRANSPORT.LAWYER." + suffix.ToUpperInvariant(), "lawyer." + email, ("lawyer." + email).ToUpperInvariant(),
            Phone(), "test-hash", now).Value, lawyerName).Value;
        var client = ClientProfile.Create(UserAccount.CreateClient("transport.client." + suffix,
            "TRANSPORT.CLIENT." + suffix.ToUpperInvariant(), "client." + email, ("client." + email).ToUpperInvariant(),
            Phone(), "test-hash", now).Value, clientName).Value;
        var otherLawyer = LawyerProfile.Create(UserAccount.CreateLawyer("other.lawyer." + suffix,
            "OTHER.LAWYER." + suffix.ToUpperInvariant(), $"lawyer.other.{suffix}@example.test",
            $"LAWYER.OTHER.{suffix.ToUpperInvariant()}@EXAMPLE.TEST", Phone(), "test-hash", now).Value, "Other lawyer " + suffix).Value;
        var otherClient = ClientProfile.Create(UserAccount.CreateClient("other.client." + suffix,
            "OTHER.CLIENT." + suffix.ToUpperInvariant(), $"client.other.{suffix}@example.test",
            $"CLIENT.OTHER.{suffix.ToUpperInvariant()}@EXAMPLE.TEST", Phone(), "test-hash", now).Value, "Other client " + suffix).Value;
        db.AddRange(lawyer, otherLawyer, client, otherClient);
        db.ConsultationRequests.AddRange(
            ConsultationRequest.CreateForGuest(reference, "Matched guest", Phone(), email,
                lawyer.Id, ConsultationType.Onsite, null, "Export transport fixture", null, now).Value,
            ConsultationRequest.CreateForGuest("OTHER-" + suffix, "Other guest", Phone(), $"guest.other.{suffix}@example.test",
                otherLawyer.Id, ConsultationType.Onsite, null, "Export transport control", null, now).Value);
        await db.SaveChangesAsync(Ct);
        return (email, lawyerName, clientName, reference);
    }

    private sealed class RequestLogSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();

        public IReadOnlyCollection<LogEvent> Events => _events;

        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
    }

    [Fact]
    public async Task AllRoutesRequireBothEffectivePermissionsAndPersistSafeAudit()
    {
        await using var factory = Factory();
        using var client = PhaseOneTestHelpers.CreateClient(factory);
        await factory.Services.SynchronizePermissionCatalogAsync(Ct);
        await factory.Services.SynchronizePermissionCatalogAsync(Ct);
        var actors = await SeedActors(factory.Services);
        await using var db = fixture.CreateContext();
        Assert.Equal(44, await db.Permissions.CountAsync(p => p.IsActive, Ct));
        PhaseOneTestHelpers.UseToken(client, actors.SuperAdmin);
        var catalog = await client.GetFromJsonAsync<JsonElement>(Base + "permissions", Ct);
        var published = catalog.EnumerateArray().SelectMany(group => group.GetProperty("permissions").EnumerateArray())
            .ToDictionary(entry => entry.GetProperty("code").GetString()!, entry => entry.GetProperty("id").GetGuid());
        Assert.All(Export, permission => Assert.Contains(permission, published.Keys));
        var label = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..8];
        using (var roleResponse = await client.PostAsJsonAsync(Base + "roles", new
        {
            nameAr = "اختبار تصدير " + label,
            nameEn = "Export catalog check " + label,
            permissionIds = Export.Select(code => published[code]).ToArray()
        }, Ct))
        {
            Assert.Equal(HttpStatusCode.Created, roleResponse.StatusCode);
        }

        foreach (var endpoint in Endpoints)
        {
            await Expect(client, null, endpoint, HttpStatusCode.Unauthorized);
            await Expect(client, actors.Lawyer, endpoint, HttpStatusCode.Forbidden);
            await Expect(client, actors.Client, endpoint, HttpStatusCode.Forbidden);
            await Expect(client, actors.Neither, endpoint, HttpStatusCode.Forbidden);
            await Expect(client, actors.ViewOnly, endpoint, HttpStatusCode.Forbidden);
            await Expect(client, actors.ExportOnly, endpoint, HttpStatusCode.Forbidden);
            await Expect(client, actors.FirstLogin, endpoint, HttpStatusCode.Forbidden);
            await Expect(client, actors.Disabled, endpoint, HttpStatusCode.Unauthorized);
            await Expect(client, actors.Stale, endpoint, HttpStatusCode.Unauthorized);
            await Expect(client, actors.Both, endpoint + "?format=CSV&searchText=synthetic.example%40test", HttpStatusCode.OK);
            await Expect(client, actors.SuperAdmin, endpoint + "?format=csv", HttpStatusCode.OK);
        }

        using (var request = new HttpRequestMessage(HttpMethod.Get, Base + "clients/export"))
        {
            PhaseOneTestHelpers.UseToken(client, actors.Both);
            request.Headers.Add("Origin", "http://localhost:4200");
            request.Headers.AcceptLanguage.ParseAdd("ar-EG;q=1,en;q=0.5");
            using var response = await client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(BusinessExportFile.ExcelContentType, response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Matches("^Avokatoo_Clients_[0-9]{8}_[0-9]{6}Z\\.xlsx$", Assert.Single(response.Headers.GetValues("X-Excel-File-Name")));
            var file = await response.Content.ReadAsByteArrayAsync(Ct);
            Assert.Equal(file.LongLength, response.Content.Headers.ContentLength);
            Assert.Equal(file.LongLength.ToString(CultureInfo.InvariantCulture), Assert.Single(response.Headers.GetValues("X-Excel-Size")));
            Assert.Contains("Content-Disposition", string.Join(',', response.Headers.GetValues("Access-Control-Expose-Headers")), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("X-Csv-Size", string.Join(',', response.Headers.GetValues("Access-Control-Expose-Headers")), StringComparison.OrdinalIgnoreCase);
        }

        await Expect(client, actors.Both, "clients/export?format=", HttpStatusCode.BadRequest, "BusinessExport.InvalidFormat");
        await Expect(client, actors.Both, "lawyers/export?approvalStatuses=Draft,Approved", HttpStatusCode.BadRequest, "BusinessExport.InvalidFilter");
        await Expect(client, actors.Both, "lawyers/export?approvalStatuses=999", HttpStatusCode.BadRequest, "BusinessExport.InvalidFilter");
        await Expect(client, actors.Both, "clients/export?registrationDateFrom=07%2F12%2F2026", HttpStatusCode.BadRequest, "BusinessExport.InvalidFilter");
        await Expect(client, actors.Both, "clients/export?registrationDateTo=2026-01-01&registrationDateFrom=2026-02-01",
            HttpStatusCode.BadRequest, "Validation.BusinessExport.InvalidDateRange");

        using (var csv = await client.GetAsync(Base + "clients/export?format=csv&searchText=synthetic.example%40test", Ct))
        {
            Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
            Assert.Equal("utf-8", csv.Content.Headers.ContentType?.CharSet);
            var text = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync(Ct));
            Assert.StartsWith("\uFEFF\"Full Name\"", text, StringComparison.Ordinal);
            Assert.EndsWith("\r\n", text, StringComparison.Ordinal);
            Assert.Contains("X-Csv-Size", csv.Headers.Select(header => header.Key), StringComparer.OrdinalIgnoreCase);
        }

        using (var request = new HttpRequestMessage(HttpMethod.Get, Base + "clients/export?format=csv&searchText=no-rows"))
        {
            request.Headers.Add("Origin", "https://unapproved.example.test");
            request.Headers.AcceptLanguage.ParseAdd("ar");
            using var response = await client.SendAsync(request, Ct);
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
            var text = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(Ct));
            Assert.StartsWith("\uFEFF\"الاسم بالكامل\"", text, StringComparison.Ordinal);
        }

        using (var swagger = await client.GetAsync("/swagger/v1/swagger.json", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
            var doc = await swagger.Content.ReadFromJsonAsync<JsonElement>(Ct);
            var operation = doc.GetProperty("paths").GetProperty(Base + "clients/export").GetProperty("get");
            Assert.Contains("`Clients.View` and `Clients.Export`", operation.GetProperty("description").GetString(),
                StringComparison.Ordinal);
            var media = operation.GetProperty("responses").GetProperty("200").GetProperty("content");
            Assert.Equal("binary", media.GetProperty("text/csv").GetProperty("schema").GetProperty("format").GetString());
        }

        var audits = await db.AdministrativeAuditLogs.AsNoTracking()
            .Where(log => log.ActorUserId == actors.BothId && Export.Contains(log.Action)).ToListAsync(Ct);
        Assert.Equal(6, audits.Count);
        Assert.All(audits, entry =>
        {
            Assert.Equal(AccountRole.Admin, entry.ActorRole);
            Assert.True(Guid.TryParse(entry.EntityId, out _));
            Assert.False(string.IsNullOrWhiteSpace(entry.CorrelationId));
            var json = JsonDocument.Parse(entry.NewValues!);
            using (json)
            {
                Assert.Contains(json.RootElement.GetProperty("format").GetString(), Formats);
                Assert.True(json.RootElement.GetProperty("fileSize").GetInt32() > 0);
                Assert.DoesNotContain("synthetic.example", json.RootElement.GetRawText(), StringComparison.Ordinal);
                Assert.DoesNotContain("no-rows", json.RootElement.GetRawText(), StringComparison.Ordinal);
            }
        });

        var role = await db.AdministrativeRoles.FindAsync([actors.ExportRoleId], Ct);
        Assert.True(role!.Deactivate(DateTime.UtcNow).IsSuccess);
        await db.SaveChangesAsync(Ct);
        foreach (var endpoint in Endpoints)
        {
            await Expect(client, actors.Both, endpoint, HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task RevocationDuringGenerationAndWriterFailureCannotReleaseOrAuditFiles()
    {
        await using var custom = Factory();
        var gate = new GatedReader();
        var writer = new ControlledWriter();
        var auditFault = new AuditFault();
        await using var factory = custom.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IBusinessExportDataReader>(gate));
            services.Replace(ServiceDescriptor.Singleton<IBusinessExportWriter>(writer));
            services.Replace(ServiceDescriptor.Singleton(Options.Create(new BusinessExportOptions { MaxRecords = 1 })));
            services.AddDbContext<LawyerPlatformDbContext>(options => options.AddInterceptors(auditFault));
        }));
        using var first = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var second = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        await factory.Services.SynchronizePermissionCatalogAsync(Ct);
        var actors = await SeedActors(factory.Services);
        PhaseOneTestHelpers.UseToken(first, actors.Both);
        PhaseOneTestHelpers.UseToken(second, actors.Both);
        var pending = first.GetAsync(Base + "clients/export?format=csv", Ct);
        try
        {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
            await Expect(second, actors.Both, "clients/export", HttpStatusCode.TooManyRequests, "BusinessExport.Busy");
            await using var db = fixture.CreateContext();
            var role = await db.AdministrativeRoles.FindAsync([actors.ExportRoleId], Ct);
            Assert.True(role!.Deactivate(DateTime.UtcNow).IsSuccess);
            await db.SaveChangesAsync(Ct);
        }
        finally
        {
            gate.Release.TrySetResult();
        }

        using var revoked = await pending;
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        Assert.Null(revoked.Content.Headers.ContentDisposition);
        Assert.Equal(1, writer.Calls);

        writer.Fail = true;
        await Expect(second, actors.SuperAdmin, "clients/export", HttpStatusCode.ServiceUnavailable, "BusinessExport.GenerationFailed");
        await using var verifyDb = fixture.CreateContext();
        Assert.Equal(0, await verifyDb.AdministrativeAuditLogs
            .CountAsync(log => log.ActorUserId == actors.BothId || log.ActorUserId == actors.SuperId, Ct));

        writer.Fail = false;
        gate.RowCount = 2;
        await Expect(second, actors.SuperAdmin, "clients/export", HttpStatusCode.BadRequest, "BusinessExport.RecordLimitExceeded");
        Assert.Equal(2, writer.Calls);
        gate.RowCount = 1;
        auditFault.Fail = true;
        await Expect(second, actors.SuperAdmin, "clients/export", HttpStatusCode.ServiceUnavailable, "BusinessExport.AuditFailed");
        Assert.Equal(0, await verifyDb.AdministrativeAuditLogs
            .CountAsync(log => log.ActorUserId == actors.SuperId, Ct));
        auditFault.Fail = false;
        await Expect(second, actors.SuperAdmin, "clients/export", HttpStatusCode.OK);
        Assert.Equal(4, writer.Calls);

        gate.Reset();
        PhaseOneTestHelpers.UseToken(first, actors.SuperAdmin);
        using (var cancelled = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            var cancelledExport = first.GetAsync(Base + "clients/export", cancelled.Token);
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cancelledExport);
            await gate.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        }

        gate.Reset();
        var staleTokenExport = first.GetAsync(Base + "clients/export", Ct);
        try
        {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
            var account = await verifyDb.UserAccounts.SingleAsync(user => user.Id == actors.SuperId, Ct);
            Assert.True(account.ChangePassword("new-revoked-hash", DateTime.UtcNow).IsSuccess);
            await verifyDb.SaveChangesAsync(Ct);
        }
        finally
        {
            gate.Release.TrySetResult();
        }
        using var staleTokenResponse = await staleTokenExport;
        Assert.Equal(HttpStatusCode.Unauthorized, staleTokenResponse.StatusCode);
        Assert.Null(staleTokenResponse.Content.Headers.ContentDisposition);
        Assert.Equal(1, await verifyDb.AdministrativeAuditLogs.CountAsync(log => log.ActorUserId == actors.SuperId, Ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectMediatrDispatchEnforcesDualPermissions(bool allowExport)
    {
        await using var factory = Factory();
        using var client = PhaseOneTestHelpers.CreateClient(factory);
        await factory.Services.SynchronizePermissionCatalogAsync(Ct);
        var actors = await SeedActors(factory.Services);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>();
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(allowExport ? actors.Both : actors.ViewOnly);
        context.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(token.Claims, "test"))
        };
        try
        {
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var database = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
            var suffix = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..10];
            var email = $"pending{suffix}@example.test";
            var pendingAccount = UserAccount.CreateClient("pending" + suffix, "PENDING" + suffix, email,
                email.ToUpperInvariant(), "01011220000", "pending-test-hash", DateTime.UtcNow).Value;
            database.UserAccounts.Add(pendingAccount);
            var result = await sender.Send(new ExportClientsQuery(new ClientExportFilters { SearchText = "no-row-test", Format = "csv" }), Ct);
            Assert.Equal(allowExport, result.IsSuccess);
            Assert.Equal(EntityState.Added, database.Entry(pendingAccount).State);
            await using var verifyDb = fixture.CreateContext();
            Assert.False(await verifyDb.UserAccounts.AnyAsync(account => account.Id == pendingAccount.Id, Ct));
            if (!allowExport)
            {
                Assert.Equal("Permission.AccessDenied", Assert.Single(result.Errors).Code);
            }
        }
        finally
        {
            context.HttpContext = null;
        }
    }

    private CustomWebApplicationFactory Factory()
        => new(Path.Combine(Path.GetTempPath(), "LawyerPlatformTests", Guid.NewGuid().ToString("N")), fixture.ConnectionString);

    private static async Task Expect(HttpClient client, string? token, string endpoint, HttpStatusCode status, string? code = null)
    {
        client.DefaultRequestHeaders.Authorization = null;
        if (token is not null)
        {
            PhaseOneTestHelpers.UseToken(client, token);
        }

        using var response = await client.GetAsync(Base + endpoint, Ct);
        var body = status == HttpStatusCode.OK ? null : await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{endpoint}: expected {status}, got {response.StatusCode}. {body}");
        Assert.True(response.Headers.CacheControl is { NoStore: true, Private: true });
        if (code is not null)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains(code, body, StringComparison.Ordinal);
        }

        if (status != HttpStatusCode.OK)
        {
            Assert.Null(response.Content.Headers.ContentDisposition);
        }
    }

    private static async Task<Actors> SeedActors(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var issuer = scope.ServiceProvider.GetRequiredService<IJwtProvider>();
        var suffix = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..10];
        var utc = DateTime.UtcNow;
        var actorId = Guid.NewGuid();
        var view = await db.Permissions.Where(p => View.Contains(p.Code)).ToListAsync(Ct);
        var export = await db.Permissions.Where(p => Export.Contains(p.Code)).ToListAsync(Ct);
        var viewRole = AdministrativeRole.Create("عرض " + suffix, "Export view " + suffix, null, null, view, actorId, utc).Value;
        var exportRole = AdministrativeRole.Create("تصدير " + suffix, "Export permission " + suffix, null, null, export, actorId, utc).Value;
        var unrelated = await db.Permissions.SingleAsync(p => p.Code == Permissions.Dashboard.View, Ct);
        var otherRole = AdministrativeRole.Create("أخرى " + suffix, "Export control " + suffix, null, null, [unrelated], actorId, utc).Value;
        db.AddRange(viewRole, exportRole, otherRole);

        UserAccount Create(AccountRole role, string prefix)
        {
            var name = prefix + suffix;
            var email = name + "@example.test";
            var phone = "01" + Random.Shared.Next(100000000, 999999999).ToString(CultureInfo.InvariantCulture);
            return (role switch
            {
                AccountRole.SuperAdmin => UserAccount.CreateSuperAdmin(actorId, name, name.ToUpperInvariant(), email,
                    email.ToUpperInvariant(), phone, "test-hash", utc),
                AccountRole.Lawyer => UserAccount.CreateLawyer(name, name.ToUpperInvariant(), email, email.ToUpperInvariant(), phone, "test-hash", utc),
                AccountRole.Client => UserAccount.CreateClient(name, name.ToUpperInvariant(), email, email.ToUpperInvariant(), phone, "test-hash", utc),
                _ => UserAccount.CreateAdmin(name, name.ToUpperInvariant(), email, email.ToUpperInvariant(), phone, "test-hash", utc)
            }).Value;
        }

        string Token(UserAccount account) => issuer.GenerateToken(account, new PasswordLifecycleState(null, false,
            account.IsFirstLogin, account.IsFirstLogin ? PasswordChangeReason.FirstLogin : PasswordChangeReason.None)).AccessToken;

        UserAccount Admin(string prefix, bool firstLogin, params AdministrativeRole[] roles)
        {
            var account = Create(AccountRole.Admin, prefix);
            if (!firstLogin)
            {
                Assert.True(account.ChangePassword("new-hash", utc).IsSuccess);
            }

            var administrator = AdministratorProfile.Create(account, "Export test " + prefix, roles, actorId, utc).Value;
            db.AddRange(account, administrator);
            return account;
        }

        var super = Create(AccountRole.SuperAdmin, "expsuper");
        Assert.True(super.ChangePassword("new-hash", utc).IsSuccess);
        var lawyer = Create(AccountRole.Lawyer, "explawyer");
        var client = Create(AccountRole.Client, "expclient");
        db.AddRange(super, lawyer, client);
        var neither = Admin("expnone", false, otherRole);
        var viewOnly = Admin("expview", false, viewRole);
        var exportOnly = Admin("exponly", false, exportRole);
        var both = Admin("expboth", false, viewRole, exportRole);
        var firstLogin = Admin("expfirst", true, viewRole, exportRole);
        var disabled = Admin("expdisabled", false, viewRole, exportRole);
        var disabledToken = Token(disabled);
        Assert.True(disabled.Deactivate(utc).IsSuccess);
        var stale = Admin("expstale", false, viewRole, exportRole);
        var staleToken = Token(stale);
        Assert.True(stale.ChangePassword("revoked-hash", utc).IsSuccess);
        await db.SaveChangesAsync(Ct);
        return new(Token(super), Token(lawyer), Token(client), Token(neither), Token(viewOnly), Token(exportOnly), Token(both),
            Token(firstLogin), disabledToken, staleToken, both.Id, super.Id, exportRole.Id);
    }

    private sealed record Actors(string SuperAdmin, string Lawyer, string Client, string Neither, string ViewOnly,
        string ExportOnly, string Both, string FirstLogin, string Disabled, string Stale, Guid BothId, Guid SuperId, Guid ExportRoleId);

    private sealed class GatedReader : IBusinessExportDataReader
    {
        private static readonly ClientExportRow Row = new("Synthetic", null, null, AccountStatus.Active, DateTime.UnixEpoch,
            null, new(0, 0, 0, 0, 0, 0, 0, 0), null, null, 0);
        public TaskCompletionSource Entered { get; private set; } = NewSignal();
        public TaskCompletionSource Release { get; private set; } = NewSignal();
        public TaskCompletionSource Cancelled { get; private set; } = NewSignal();
        public int RowCount { get; set; }

        public void Reset()
        {
            Entered = NewSignal();
            Release = NewSignal();
            Cancelled = NewSignal();
        }

        private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<ClientExportRow>> ReadClientsAsync(ClientExportFilters filters, int limit,
            CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            try
            {
                await Release.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled.TrySetResult();
                throw;
            }
            return Enumerable.Repeat(Row, Math.Min(limit, RowCount)).ToArray();
        }

        public Task<IReadOnlyList<LawyerExportRow>> ReadLawyersAsync(LawyerExportFilters filters, int limit, bool arabic,
            CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<ConsultationExportRow>> ReadConsultationsAsync(ConsultationExportFilters filters, int limit,
            bool arabic, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BuildingBlock.Domain.Results.Error?> ValidateReferencesAsync(IExportLocationFilters filters,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class AuditFault : SaveChangesInterceptor
    {
        public bool Fail { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Fail && eventData.Context?.ChangeTracker.Entries<AdministrativeAuditLog>()
                .Any(entry => entry.State == EntityState.Added) == true)
            {
                throw new InvalidOperationException("Synthetic audit save failure.");
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class ControlledWriter : IBusinessExportWriter
    {
        public bool Fail { get; set; }
        public int Calls { get; private set; }
        public byte[] Write<T>(ExportSheet<T> sheet, BusinessExportFormat format, CancellationToken cancellationToken)
        {
            Calls++;
            if (Fail)
            {
                throw new InvalidOperationException("Synthetic writer failure.");
            }

            return [0x41];
        }
    }
}
