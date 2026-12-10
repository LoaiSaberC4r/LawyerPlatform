using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure.Persistence;
using LawyerPlatform.Infrastructure.Seeding;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using LawyerPlatform.Application.Notifications.Email;
using LawyerPlatform.Application.Abstractions.Consultations;
using LawyerPlatform.Application.Abstractions.Seeding;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LawyerPlatform.IntegrationTests;

public sealed class ConsultationRequestCreationEndpointsTests
{
    private const string LawyerPublicPhoneNumber = "01012345678";

    [Fact]
    public async Task SwaggerDocumentsConsultationTypesAndPublicSettingsEndpoint()
    {
        await using var factory = await CreateFactoryAsync();
        using var client = CreateClient(factory);

        var swagger = await client.GetFromJsonAsync<JsonElement>(
            "/swagger/v1/swagger.json",
            TestContext.Current.CancellationToken);
        var schemas = swagger.GetProperty("components").GetProperty("schemas");
        foreach (var schemaName in new[]
                 {
                     "CreateGuestConsultationRequest",
                     "CreateClientConsultationRequest"
                 })
        {
            Assert.Equal(
                ["Online", "Onsite"],
                schemas.GetProperty(schemaName)
                    .GetProperty("properties")
                    .GetProperty("consultationType")
                    .GetProperty("enum")
                    .EnumerateArray()
                    .Select(item => item.GetString()!)
                    .ToArray());
        }

        Assert.True(swagger.GetProperty("paths").TryGetProperty(
            "/api/v1/public/lawyers/{lawyerId}/consultation-settings",
            out _));
    }

    [Fact]
    public async Task GuestCreationValidatesIdentityLawyerSpecializationAndPreferredTime()
    {
        await using var factory = await CreateFactoryAsync();
        var eligibleLawyerId = await CreateLawyerAsync(factory, "guest.eligible", complete: true, approved: true, accountActive: true);
        var draftLawyerId = await CreateLawyerAsync(factory, "guest.draft", complete: true, approved: false, accountActive: true);
        var inactiveLawyerId = await CreateLawyerAsync(factory, "guest.inactive", complete: true, approved: true, accountActive: false);
        var incompleteLawyerId = await CreateLawyerAsync(factory, "guest.incomplete", complete: false, approved: true, accountActive: true);
        await ConfigureAllWeekAvailabilityAsync(factory, eligibleLawyerId);
        using var client = CreateClient(factory);

        Assert.Equal(
            HttpStatusCode.OK,
            (await client.GetAsync(
                $"/api/v1/public/lawyers/{eligibleLawyerId}/consultation-settings",
                TestContext.Current.CancellationToken)).StatusCode);
        foreach (var hiddenLawyerId in new[] { draftLawyerId, inactiveLawyerId, incompleteLawyerId })
        {
            Assert.Equal(
                HttpStatusCode.NotFound,
                (await client.GetAsync(
                    $"/api/v1/public/lawyers/{hiddenLawyerId}/consultation-settings",
                    TestContext.Current.CancellationToken)).StatusCode);
        }

        var success = await PostGuestAsync(client, eligibleLawyerId, specializationId: null);
        Assert.Equal(HttpStatusCode.Created, success.StatusCode);
        var created = await success.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("New", created.GetProperty("status").GetString());
        Assert.Equal("Online", created.GetProperty("consultationType").GetString());
        Assert.Equal(500m, created.GetProperty("consultationPrice").GetDecimal());
        Assert.Matches(
            "^AV-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{6}$",
            created.GetProperty("referenceNumber").GetString()!);
        Assert.DoesNotContain("smtp", created.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("emailSent", created.GetRawText(), StringComparison.OrdinalIgnoreCase);

        var guestWithoutEmail = await client.PostAsJsonAsync("/api/v1/public/consultation-requests", new
        {
            agreements = AgreementTestData.Client,
            lawyerId = eligibleLawyerId,
            consultationType = "Online",
            fullName = "Guest Without Email",
            phoneNumber = "01012345679",
            description = "Private guest description"
        }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, guestWithoutEmail.StatusCode);
        var guestWithoutEmailBody = await guestWithoutEmail.Content.ReadFromJsonAsync<JsonElement>(
            TestContext.Current.CancellationToken);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
            var createdId = created.GetProperty("id").GetGuid();
            var guestWithoutEmailId = guestWithoutEmailBody.GetProperty("id").GetGuid();
            var withEmailNotifications = await context.EmailOutboxMessages
                .AsNoTracking()
                .Where(message => message.AggregateId == createdId)
                .ToListAsync(TestContext.Current.CancellationToken);
            var withoutEmailNotifications = await context.EmailOutboxMessages
                .AsNoTracking()
                .Where(message => message.AggregateId == guestWithoutEmailId)
                .ToListAsync(TestContext.Current.CancellationToken);

            Assert.Equal(2, withEmailNotifications.Count);
            Assert.Contains(withEmailNotifications, message =>
                message.NotificationType == EmailNotificationType.ConsultationRequestCreatedForLawyer);
            Assert.Contains(withEmailNotifications, message =>
                message.NotificationType == EmailNotificationType.ConsultationRequestCreatedConfirmation);
            var confirmation = Assert.Single(withEmailNotifications, message =>
                message.NotificationType == EmailNotificationType.ConsultationRequestCreatedConfirmation);
            var lawyerNotification = Assert.Single(withEmailNotifications, message =>
                message.NotificationType == EmailNotificationType.ConsultationRequestCreatedForLawyer);
            AssertCreationContactBehavior(confirmation.HtmlBody);
            Assert.Contains(
                created.GetProperty("referenceNumber").GetString()!,
                confirmation.HtmlBody,
                StringComparison.Ordinal);
            Assert.Contains("01012345678", confirmation.HtmlBody, StringComparison.Ordinal);
            Assert.DoesNotContain(LawyerPublicPhoneNumber, lawyerNotification.HtmlBody, StringComparison.Ordinal);
            Assert.DoesNotContain("Lawyer Phone Number:", lawyerNotification.HtmlBody, StringComparison.Ordinal);
            Assert.DoesNotContain(withEmailNotifications, message =>
                message.HtmlBody.Contains("Legal consultation description", StringComparison.Ordinal));
            Assert.Single(withoutEmailNotifications);
            Assert.Equal(
                EmailNotificationType.ConsultationRequestCreatedForLawyer,
                withoutEmailNotifications[0].NotificationType);
            Assert.DoesNotContain(
                "Private guest description",
                withoutEmailNotifications[0].HtmlBody,
                StringComparison.Ordinal);
        }

        var missingName = await client.PostAsJsonAsync("/api/v1/public/consultation-requests", new
        {
            agreements = AgreementTestData.Client,
            lawyerId = eligibleLawyerId,
            consultationType = "Online",
            fullName = "",
            phoneNumber = "01012345678",
            description = "Description"
        }, TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode)422, missingName.StatusCode);

        var missingPhone = await client.PostAsJsonAsync("/api/v1/public/consultation-requests", new
        {
            agreements = AgreementTestData.Client,
            lawyerId = eligibleLawyerId,
            consultationType = "Online",
            fullName = "Guest",
            phoneNumber = "",
            description = "Description"
        }, TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode)422, missingPhone.StatusCode);

        var invalidEmail = await client.PostAsJsonAsync("/api/v1/public/consultation-requests", new
        {
            agreements = AgreementTestData.Client,
            lawyerId = eligibleLawyerId,
            consultationType = "Online",
            fullName = "Guest",
            phoneNumber = "01012345678",
            email = "invalid-email",
            description = "Description"
        }, TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode)422, invalidEmail.StatusCode);

        await AssertErrorAsync(
            await PostGuestAsync(client, Guid.NewGuid(), null),
            HttpStatusCode.UnprocessableEntity,
            "ConsultationRequest.LawyerUnavailable");
        await AssertErrorAsync(
            await PostGuestAsync(client, draftLawyerId, null),
            HttpStatusCode.UnprocessableEntity,
            "ConsultationRequest.LawyerUnavailable");
        await AssertErrorAsync(
            await PostGuestAsync(client, inactiveLawyerId, null),
            HttpStatusCode.UnprocessableEntity,
            "ConsultationRequest.LawyerUnavailable");
        await AssertErrorAsync(
            await PostGuestAsync(client, incompleteLawyerId, null),
            HttpStatusCode.UnprocessableEntity,
            "ConsultationRequest.LawyerUnavailable");
        await AssertErrorAsync(
            await PostGuestAsync(client, eligibleLawyerId, 999999),
            HttpStatusCode.NotFound,
            "LegalSpecialization.NotFound");
        await AssertErrorAsync(
            await PostGuestAsync(client, eligibleLawyerId, 2),
            HttpStatusCode.UnprocessableEntity,
            "ConsultationRequest.SpecializationNotOfferedByLawyer");

        await SetSpecializationActiveAsync(factory, 1, isActive: false);
        await AssertErrorAsync(
            await PostGuestAsync(client, eligibleLawyerId, 1),
            HttpStatusCode.UnprocessableEntity,
            "LegalSpecialization.Inactive");
        await SetSpecializationActiveAsync(factory, 1, isActive: true);

        var past = await client.PostAsJsonAsync("/api/v1/public/consultation-requests", new
        {
            agreements = AgreementTestData.Client,
            lawyerId = eligibleLawyerId,
            consultationType = "Online",
            fullName = "Guest",
            phoneNumber = "01012345678",
            description = "Description",
            preferredAppointmentOnUtc = DateTime.UtcNow.AddMinutes(-1)
        }, TestContext.Current.CancellationToken);
        await AssertErrorAsync(
            past,
            HttpStatusCode.UnprocessableEntity,
            "ConsultationRequest.PreferredAppointmentMustBeFuture");

        var missingType = await client.PostAsJsonAsync("/api/v1/public/consultation-requests", new
        {
            agreements = AgreementTestData.Client,
            lawyerId = eligibleLawyerId,
            fullName = "Guest",
            phoneNumber = "01012345678",
            description = "Description"
        }, TestContext.Current.CancellationToken);
        await AssertErrorAsync(
            missingType,
            HttpStatusCode.UnprocessableEntity,
            "Validation.ConsultationRequest.InvalidConsultationType");
    }

    [Fact]
    public async Task AuthenticatedClientCreationUsesCurrentProfileAndCannotBeImpersonated()
    {
        await using var factory = await CreateFactoryAsync();
        var lawyerId = await CreateLawyerAsync(factory, "client.target", complete: true, approved: true, accountActive: true);
        await ConfigureAllWeekAvailabilityAsync(factory, lawyerId);
        using var client = CreateClient(factory);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/v1/client/consultation-requests", new
            {
                lawyerId,
                consultationType = "Online",
                description = "Anonymous attempt"
            }, TestContext.Current.CancellationToken)).StatusCode);

        var clientProfileId = await RegisterAndLoginClientAsync(client);
        var fakeClientProfileId = Guid.NewGuid();
        var response = await client.PostAsJsonAsync("/api/v1/client/consultation-requests", new
        {
            lawyerId,
            consultationType = "Online",
            legalSpecializationId = 1,
            description = "  Authenticated client request  ",
            preferredAppointmentOnUtc = DateTime.UtcNow.AddDays(1),
            clientProfileId = fakeClientProfileId,
            fullName = "Impersonated Name",
            phoneNumber = "01099999999"
        }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var stored = await context.ConsultationRequests
            .AsNoTracking()
            .SingleAsync(
                item => item.Id == body.GetProperty("id").GetGuid(),
                TestContext.Current.CancellationToken);
        Assert.Equal(clientProfileId, stored.ClientProfileId);
        Assert.NotEqual(fakeClientProfileId, stored.ClientProfileId);
        Assert.Null(stored.GuestFullName);
        Assert.Null(stored.GuestPhoneNumber);
        Assert.Equal("Authenticated client request", stored.Description);
        Assert.Equal(ConsultationRequestStatus.New, stored.Status);
        Assert.Equal(ConsultationType.Online, stored.ConsultationType);
        Assert.Equal(500m, stored.ConsultationPrice);

        var notifications = await context.EmailOutboxMessages
            .AsNoTracking()
            .Where(message => message.AggregateId == stored.Id)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, notifications.Count);
        Assert.Contains(notifications, message =>
            message.NotificationType == EmailNotificationType.ConsultationRequestCreatedForLawyer &&
            message.RecipientEmail == "client.target@example.test");
        Assert.Contains(notifications, message =>
            message.NotificationType == EmailNotificationType.ConsultationRequestCreatedConfirmation &&
            message.RecipientEmail == "consultation.client@example.test");
        var confirmation = Assert.Single(notifications, message =>
            message.NotificationType == EmailNotificationType.ConsultationRequestCreatedConfirmation);
        AssertCreationContactBehavior(confirmation.HtmlBody);
        Assert.Contains(body.GetProperty("referenceNumber").GetString()!, confirmation.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("01085858585", confirmation.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("01099999999", confirmation.HtmlBody, StringComparison.Ordinal);
        Assert.All(notifications, message =>
        {
            Assert.DoesNotContain("Authenticated client request", message.HtmlBody, StringComparison.Ordinal);
            Assert.DoesNotContain("Impersonated Name", message.HtmlBody, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ReferenceNumberDatabaseCollisionRetriesWithANewBoundedCandidate()
    {
        await using var rootFactory = new AgreementEnabledWebApplicationFactory();
        await using var factory = rootFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IConsultationReferenceNumberGenerator>();
                services.AddSingleton<IConsultationReferenceNumberGenerator>(
                    new DeterministicReferenceNumberGenerator("AV-222222", "AV-333333"));
            }));
        await SeedFactoryAsync(factory);
        var lawyerId = await CreateLawyerAsync(
            factory, "collision.retry", complete: true, approved: true, accountActive: true);
        await ConfigureAllWeekAvailabilityAsync(factory, lawyerId);
        await SeedReferenceCollisionAsync(factory, lawyerId, "AV-222222");
        using var client = CreateClient(factory);

        var response = await PostGuestAsync(client, lawyerId, specializationId: null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("AV-333333", body.GetProperty("referenceNumber").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        Assert.Equal(1, await context.ConsultationRequests.CountAsync(
            request => request.ReferenceNumber == "AV-333333",
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExhaustedReferenceNumberDatabaseCollisionsReturnStableConflictWithoutA500()
    {
        await using var rootFactory = new AgreementEnabledWebApplicationFactory();
        await using var factory = rootFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IConsultationReferenceNumberGenerator>();
                services.AddSingleton<IConsultationReferenceNumberGenerator>(
                    new DeterministicReferenceNumberGenerator("AV-222222"));
            }));
        await SeedFactoryAsync(factory);
        var lawyerId = await CreateLawyerAsync(
            factory, "collision.exhausted", complete: true, approved: true, accountActive: true);
        await ConfigureAllWeekAvailabilityAsync(factory, lawyerId);
        await SeedReferenceCollisionAsync(factory, lawyerId, "AV-222222");
        using var client = CreateClient(factory);

        var response = await PostGuestAsync(client, lawyerId, specializationId: null);

        await AssertErrorAsync(
            response,
            HttpStatusCode.Conflict,
            "ConsultationRequest.ReferenceNumberConflict");
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        Assert.Equal(1, await context.ConsultationRequests.CountAsync(
            request => request.ReferenceNumber == "AV-222222",
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GuestCreationHasDedicatedRateLimit()
    {
        await using var factory = await CreateFactoryAsync();
        using var client = CreateClient(factory);
        var statuses = new List<HttpStatusCode>();
        for (var index = 0; index < 21; index++)
        {
            statuses.Add((await PostGuestAsync(client, Guid.NewGuid(), null)).StatusCode);
        }

        Assert.Equal(20, statuses.Count(status => status == HttpStatusCode.UnprocessableEntity));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }

    private static async Task<CustomWebApplicationFactory> CreateFactoryAsync()
    {
        var factory = new AgreementEnabledWebApplicationFactory();
        await factory.SeedDatabaseAsync(TestContext.Current.CancellationToken);
        return factory;
    }

    private static async Task SeedFactoryAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IEnsureSeeding>()
            .SeedDatabaseAsync(TestContext.Current.CancellationToken);
    }

    private static async Task SeedReferenceCollisionAsync(
        WebApplicationFactory<Program> factory,
        Guid lawyerId,
        string referenceNumber)
    {
        var request = ConsultationRequest.CreateForGuest(
            referenceNumber,
            "Existing Guest",
            "01044444444",
            null,
            lawyerId,
            ConsultationType.Online,
            null,
            "Existing collision record",
            null,
            DateTime.UtcNow,
            500m).Value;
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        context.ConsultationRequests.Add(request);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory)
        => factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

    private static Task<HttpResponseMessage> PostGuestAsync(
        HttpClient client,
        Guid lawyerId,
        int? specializationId)
        => client.PostAsJsonAsync("/api/v1/public/consultation-requests", new
        {
            agreements = AgreementTestData.Client,
            lawyerId,
            consultationType = "Online",
            legalSpecializationId = specializationId,
            fullName = "Guest Requester",
            phoneNumber = "01012345678",
            email = "guest@example.test",
            description = "Legal consultation description"
        }, TestContext.Current.CancellationToken);

    private static async Task<Guid> RegisterAndLoginClientAsync(HttpClient client)
    {
        const string userName = "consultation.client";
        const string password = "ClientPassword1";
        var register = await client.PostAsJsonAsync("/api/v1/auth/clients/register", new
        {
            agreements = AgreementTestData.Client,
            fullName = "Consultation Client",
            userName,
            email = "consultation.client@example.test",
            phoneNumber = "01085858585",
            password
        }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        var registered = await register.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            userNameOrEmail = userName,
            password
        }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var loginBody = await login.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            loginBody.GetProperty("accessToken").GetString());
        return registered.GetProperty("clientProfileId").GetGuid();
    }

    internal static async Task<Guid> CreateLawyerAsync(
        WebApplicationFactory<Program> factory,
        string userName,
        bool complete,
        bool approved,
        bool accountActive)
    {
        var nowUtc = new DateTime(2026, 8, 5, 12, 0, 0, DateTimeKind.Utc);
        var normalized = userName.ToUpperInvariant();
        var account = UserAccount.CreateLawyer(
            userName,
            normalized,
            $"{userName}@example.test",
            $"{normalized}@EXAMPLE.TEST",
            $"0108{Math.Abs(userName.GetHashCode(StringComparison.Ordinal)) % 10_000_000:D7}",
            "hash",
            nowUtc).Value;
        var profile = LawyerProfile.Create(account, $"{userName} Lawyer").Value;
        if (complete)
        {
            profile.UpdateProfessionalProfile($"{userName} Lawyer", "Attorney", "Biography", 8, $"REG-{normalized}");
            var area = EgyptLocationSeedCatalog.Areas[0];
            var city = EgyptLocationSeedCatalog.Cities.Single(item => item.Id == area.CityId);
            profile.UpsertPrimaryOffice(
                city.GovernorateId,
                city.Id,
                area.Id,
                "Complete address",
                LawyerPublicPhoneNumber,
                30.044420m,
                31.235712m);
            profile.ReplaceSpecializations([1]);
            profile.AddDocument("IdentityVerification", $"docs/{userName}-id.pdf", "id.pdf", "application/pdf", 100, nowUtc);
            profile.AddDocument("ProfessionalMembership", $"docs/{userName}-member.pdf", "member.pdf", "application/pdf", 100, nowUtc);
        }

        if (approved)
        {
            profile.SubmitForApproval(account.Id, true, true, nowUtc.AddMinutes(1));
            LegacyLawyerFixture.Approve(profile, Guid.Parse("11111111-1111-1111-1111-111111111111"), nowUtc.AddMinutes(2));
        }

        if (!accountActive)
        {
            account.Deactivate(nowUtc.AddMinutes(3));
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        context.LawyerProfiles.Add(profile);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return profile.Id;
    }

    private static async Task SetSpecializationActiveAsync(
        WebApplicationFactory<Program> factory,
        int id,
        bool isActive)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE LegalSpecializations SET IsActive = {isActive} WHERE Id = {id}",
            TestContext.Current.CancellationToken);
    }

    private static async Task ConfigureAllWeekAvailabilityAsync(
        WebApplicationFactory<Program> factory,
        Guid lawyerId)
    {
        var periods = Enum.GetValues<DayOfWeek>()
            .Select(day => new LawyerAvailabilityPeriod(
                ConsultationType.Online,
                day,
                TimeOnly.MinValue,
                TimeOnly.FromTimeSpan(TimeSpan.FromTicks(TimeSpan.TicksPerDay - 1))))
            .ToArray();
        var settings = LawyerConsultationSettings.Create(
            lawyerId,
            500m,
            periods,
            DateTime.UtcNow).Value;

        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        context.LawyerConsultationSettings.Add(settings);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task AssertErrorAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Contains(
            body.GetProperty("errors").EnumerateArray(),
            error => error.GetProperty("code").GetString() == expectedCode);
    }

    private static void AssertCreationContactBehavior(string htmlBody)
    {
        Assert.Contains("رقم هاتف المحامي:", htmlBody, StringComparison.Ordinal);
        Assert.Contains("Lawyer Phone Number:", htmlBody, StringComparison.Ordinal);
        Assert.Contains(LawyerPublicPhoneNumber, htmlBody, StringComparison.Ordinal);
        Assert.Contains(
            "في حالة موافقة المحامي على طلب الاستشارة، سيتم إرسال موقع مكتب المحامي وفق القواعد الحالية للنظام.",
            htmlBody,
            StringComparison.Ordinal);
        Assert.Contains(
            "If the lawyer approves your consultation request, the lawyer&#39;s office location will be sent according to the platform&#39;s current rules.",
            htmlBody,
            StringComparison.Ordinal);
        Assert.DoesNotContain("google.com/maps", htmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("30.044420", htmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("31.235712", htmlBody, StringComparison.Ordinal);
        Assert.Contains("https://frontend.example.test/consultation/track", htmlBody, StringComparison.Ordinal);
        Assert.Contains("Track Consultation Request", htmlBody, StringComparison.Ordinal);
        Assert.Contains("متابعة طلب الاستشارة", htmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("track?", htmlBody, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class DeterministicReferenceNumberGenerator(params string[] values)
        : IConsultationReferenceNumberGenerator
    {
        private int _index = -1;

        public string Generate()
        {
            var index = Interlocked.Increment(ref _index);
            return values[Math.Min(index, values.Length - 1)];
        }
    }
}
