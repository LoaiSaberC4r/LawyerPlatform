using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LawyerPlatform.Application.Features.AdminLegalDocuments;
using LawyerPlatform.Application.Features.PublicLegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Infrastructure.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LawyerPlatform.IntegrationTests;

public sealed class LegalDocumentsApiTests
{
    internal const string Admin = "/api/v1/admin/legal-documents";
    internal const string Public = "/api/v1/public/legal-documents";
    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FixedTypesAndBilingualLifecycleWorkThroughExactRoutes()
    {
        await using var factory = new CustomWebApplicationFactory();
        using var anonymous = PhaseOneTestHelpers.CreateClient(factory);
        using var client = PhaseOneTestHelpers.CreateClient(factory);
        await factory.SeedDatabaseAsync(Ct);

        await LegalAgreementAcceptanceApiTests.SeedLegacyClientAsync(factory.Services, "legal-regression", "01012347777");
        PhaseOneTestHelpers.UseToken(anonymous, await PhaseOneTestHelpers.LoginAndReadTokenAsync(
            anonymous, "legal-regression", PhaseOneTestHelpers.ClientPassword, Ct));
        await ProblemAsync(await anonymous.GetAsync(Admin, Ct), HttpStatusCode.Forbidden);
        anonymous.DefaultRequestHeaders.Authorization = null;
        await ProblemAsync(await anonymous.GetAsync(Admin, Ct), HttpStatusCode.Unauthorized);
        Assert.Empty((await JsonAsync(await anonymous.GetAsync(Public, Ct))).EnumerateArray());
        await ProblemAsync(await anonymous.GetAsync(Public + "/PrivacyPolicy", Ct), HttpStatusCode.NotFound,
            "LegalDocument.NotPublished");
        await ProblemAsync(await anonymous.GetAsync(Public + "/2", Ct), HttpStatusCode.BadRequest, "LegalDocument.InvalidType");

        var initial = await PhaseOneTestHelpers.LoginAndReadTokenAsync(client, "superadmin", "InitialPassword1", Ct);
        PhaseOneTestHelpers.UseToken(client, initial);
        await ProblemAsync(await client.GetAsync(Admin, Ct), HttpStatusCode.Forbidden);
        Assert.Empty((await JsonAsync(await client.GetAsync(Public, Ct))).EnumerateArray());
        PhaseOneTestHelpers.UseToken(client, await PhaseOneTestHelpers.LoginAndChangeAdminPasswordAsync(client, Ct));

        var types = (await JsonAsync(await client.GetAsync(Admin, Ct))).EnumerateArray().ToArray();
        Assert.Equal(Enum.GetNames<LegalDocumentType>(), types.Select(item => item.GetProperty("documentType").GetString()));
        Assert.All(types, item => Assert.Equal(0, item.GetProperty("lastVersionNumber").GetInt32()));

        const string versions = Admin + "/PrivacyPolicy/versions";
        using var created = await client.PostAsync(versions, null, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var first = await created.Content.ReadFromJsonAsync<AdminLegalDocumentVersionResponse>(Ct);
        Assert.NotNull(first);
        Assert.Equal("", first.ContentEn);
        Assert.Equal("Draft", first.Status);
        var path = PathFor(first);
        Assert.Equal(path, created.Headers.Location?.AbsolutePath);
        Assert.Equal(first, await client.GetFromJsonAsync<AdminLegalDocumentVersionResponse>(created.Headers.Location, Ct));
        await ProblemAsync(await client.PostAsJsonAsync(versions, new { }, Ct), HttpStatusCode.Conflict,
            "LegalDocument.DraftAlreadyExists");
        await ProblemAsync(await PublishAsync(client, first), HttpStatusCode.BadRequest, "LegalDocument.IncompleteContent");
        await ProblemAsync(await client.GetAsync(Admin + "/LawyerAgreement/versions/" + first.VersionId, Ct),
            HttpStatusCode.NotFound, "LegalDocument.VersionNotFound");
        await ProblemAsync(await client.GetAsync(versions + "?status=4", Ct), HttpStatusCode.BadRequest, "LegalDocument.InvalidStatus");
        await ProblemAsync(await client.GetAsync(versions + "?pageSize=100&pageNumber=2147483647", Ct), HttpStatusCode.BadRequest);

        await ProblemAsync(await client.GetAsync(versions + "?status=", Ct), HttpStatusCode.BadRequest, "LegalDocument.InvalidStatus");
        await ProblemAsync(await client.PostAsJsonAsync(Admin + "/LawyerAgreement/versions", new
        {
            sourceVersionId = first.VersionId
        }, Ct), HttpStatusCode.BadRequest, "LegalDocument.InvalidSourceVersion");

        await ProblemAsync(await client.PutAsJsonAsync(path, new
        {
            first.RowVersion,
            contentEn = new string('a', LegalDocumentText.ContentLimit + 1)
        }, Ct), HttpStatusCode.BadRequest, "LegalDocument.ContentTooLarge");

        var saved = await SaveAsync(client, first, "First", htmlEn:
            "<p id=\"private-title\" onclick=\"blocked\">First version</p><script>private-script-text</script>");
        Assert.Equal("<p>First version</p>", saved.ContentEn);
        Assert.NotEqual(first.RowVersion, saved.RowVersion);
        await ProblemAsync(await client.PutAsJsonAsync(path, new { first.RowVersion }, Ct), HttpStatusCode.Conflict,
            "LegalDocument.ConcurrencyConflict");
        var noOp = await SaveAsync(client, saved, "First", htmlEn: "<p>First version</p>");
        Assert.NotEqual(saved.RowVersion, noOp.RowVersion);
        var published = await VersionAsync(await PublishAsync(client, noOp));
        Assert.Equal("Published", published.Status);
        Assert.Equal(published.PublishedOnUtc, published.EffectiveFromUtc);

        using (var localized = await ReadPublicAsync(anonymous, "PrivacyPolicy", "en"))
        {
            Assert.True(localized.Headers.CacheControl?.NoStore);
            Assert.Contains("Accept-Language", localized.Headers.Vary, StringComparer.OrdinalIgnoreCase);
            var payload = await localized.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal("First", payload.GetProperty("title").GetString());
            Assert.Equal(published.VersionId, payload.GetProperty("versionId").GetGuid());
            Assert.False(payload.TryGetProperty("rowVersion", out _));
            Assert.False(payload.TryGetProperty("contentAr", out _));
        }
        foreach (var language in new string?[] { "ar-EG", "fr", null })
        {
            using var response = await ReadPublicAsync(anonymous, "PrivacyPolicy", language);
            var arabic = await response.Content.ReadFromJsonAsync<PublishedLegalDocumentResponse>(Ct);
            Assert.Equal("ar", arabic?.Language);
            Assert.Equal("<p>المحتوى</p>", arabic?.Content);
        }
        var publicList = (await JsonAsync(await anonymous.GetAsync(Public, Ct))).EnumerateArray().ToArray();
        var metadata = Assert.Single(publicList);
        Assert.False(metadata.TryGetProperty("content", out _));
        Assert.Equal("PrivacyPolicy", metadata.GetProperty("documentType").GetString());

        await ProblemAsync(await client.PostAsJsonAsync(path + "/deactivate",
            new { published.RowVersion, reason = "private reason" }, Ct), HttpStatusCode.Conflict,
            "LegalDocument.DeactivationNotAllowed");
        var second = await CreateAsync(client, "PrivacyPolicy");
        Assert.Equal(published.VersionId, second.SourceVersionId);
        Assert.Equal(published.ContentEn, second.ContentEn);
        Assert.Null(second.PublishedOnUtc);
        Assert.Equal("", second.ChangeSummary);
        await ProblemAsync(await PublishAsync(client, second), HttpStatusCode.BadRequest, "LegalDocument.ChangeSummaryRequired");
        var next = await VersionAsync(await PublishAsync(client, await SaveAsync(client, second, "Second", "Revision")));
        var old = await client.GetFromJsonAsync<AdminLegalDocumentVersionResponse>(path, Ct);
        Assert.NotNull(old);
        Assert.Equal("Archived", old.Status);
        Assert.Equal(published.ContentEn, old.ContentEn);
        Assert.Equal(next.EffectiveFromUtc, old.EffectiveToUtc);

        var history = await JsonAsync(await client.GetAsync(versions + "?status=Archived&pageSize=1", Ct));
        Assert.Equal(1, history.GetProperty("totalItems").GetInt32());
        var item = Assert.Single(history.GetProperty("items").EnumerateArray());
        Assert.Equal(old.VersionId, item.GetProperty("versionId").GetGuid());
        Assert.False(item.TryGetProperty("contentEn", out _));

        var copy = await CreateAsync(client, "PrivacyPolicy", old.VersionId);
        Assert.Equal(old.VersionId, copy.SourceVersionId);
        Assert.Equal(old.ContentEn, copy.ContentEn);
        await ProblemAsync(await DeleteAsync(client, copy, "*"), HttpStatusCode.BadRequest, "LegalDocument.InvalidRowVersion");
        await ProblemAsync(await DeleteAsync(client, copy, $"\"{old.RowVersion}\""), HttpStatusCode.Conflict,
            "LegalDocument.ConcurrencyConflict");
        using var deleted = await DeleteAsync(client, copy);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal("", await deleted.Content.ReadAsStringAsync(Ct));
        await ProblemAsync(await DeleteAsync(client, copy), HttpStatusCode.NotFound, "LegalDocument.VersionNotFound");
        await ProblemAsync(await client.PostAsJsonAsync(versions, new { sourceVersionId = copy.VersionId }, Ct),
            HttpStatusCode.BadRequest, "LegalDocument.InvalidSourceVersion");
        var afterDelete = await CreateAsync(client, "PrivacyPolicy");
        Assert.Equal(4, afterDelete.VersionNumber);
        Assert.Equal(next.VersionId, afterDelete.SourceVersionId);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var audits = await db.AdministrativeAuditLogs.Where(entry =>
            entry.EntityType == "LegalDocumentVersion").ToListAsync(Ct);
        Assert.Single(audits, entry => entry.Action == "LegalDocumentVersion.Archived");
        Assert.Equal(2, audits.Count(entry => entry.Action == "LegalDocumentVersion.Published"));
        foreach (var entry in audits)
        {
            Assert.DoesNotContain("First version", entry.NewValues ?? "", StringComparison.Ordinal);
            Assert.DoesNotContain("private-script-text", entry.NewValues ?? "", StringComparison.Ordinal);
            Assert.DoesNotContain("private reason", entry.NewValues ?? "", StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SwaggerPreflightAndMediatRExposeTheSameAccessContract()
    {
        await using var factory = new CustomWebApplicationFactory();
        using var client = PhaseOneTestHelpers.CreateClient(factory);
        using var preflight = new HttpRequestMessage(HttpMethod.Options, Admin + $"/PrivacyPolicy/versions/{Guid.NewGuid()}");
        preflight.Headers.Add("Origin", "http://localhost:4200");
        preflight.Headers.Add("Access-Control-Request-Method", "DELETE");
        preflight.Headers.Add("Access-Control-Request-Headers", "if-match,authorization");
        using var response = await client.SendAsync(preflight, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains("if-match", string.Join(',', response.Headers.GetValues("Access-Control-Allow-Headers")),
            StringComparison.OrdinalIgnoreCase);

        var swagger = await JsonAsync(await client.GetAsync("/swagger/v1/swagger.json", Ct), verifyNoStore: false);
        var legal = swagger.GetProperty("paths").EnumerateObject()
            .Where(path => path.Name.Contains("legal-documents", StringComparison.Ordinal))
            .ToDictionary(path => path.Name, path => path.Value, StringComparer.Ordinal);
        Assert.Equal(13, legal.Values.Sum(path => path.EnumerateObject().Count()));
        foreach (var suffix in new[] { "/deleted", "/{versionId}/deletion-eligibility", "/{versionId}/permanent" })
        {
            var operation = Assert.Single(legal[Admin + "/{documentType}/versions" + suffix].EnumerateObject());
            var description = operation.Value.GetProperty("description").GetString();
            Assert.Contains("LegalDocuments.View", description, StringComparison.Ordinal);
            Assert.Contains("LegalDocuments.HardDeleteDraft", description, StringComparison.Ordinal);
        }
        var versionPath = legal[Admin + "/{documentType}/versions/{versionId}"];
        var delete = versionPath.GetProperty("delete");
        Assert.Contains("LegalDocuments.DeleteDraft", delete.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.True(delete.GetProperty("responses").TryGetProperty("204", out var noContent));
        Assert.False(noContent.TryGetProperty("content", out _));
        var ifMatch = Assert.Single(delete.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "If-Match");
        Assert.True(ifMatch.GetProperty("required").GetBoolean());
        Assert.Equal("header", ifMatch.GetProperty("in").GetString());
        Assert.False(delete.TryGetProperty("requestBody", out _));
        var type = Assert.Single(delete.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "documentType");
        Assert.Equal(4, type.GetProperty("schema").GetProperty("enum").GetArrayLength());
        var schema = swagger.GetProperty("components").GetProperty("schemas").GetProperty("UpdateLegalDocumentDraftRequest");
        Assert.Equal(100_000, schema.GetProperty("properties").GetProperty("contentAr").GetProperty("maxLength").GetInt32());

        await using var scope = factory.Services.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        Assert.Equal("Common.Unauthorized", Assert.Single((await sender.Send(new GetAdminLegalDocumentsQuery(), Ct)).Errors).Code);
        Assert.True((await sender.Send(new CreateLegalDocumentVersionCommand("PrivacyPolicy", null), Ct)).IsFailure);
        Assert.Empty((await sender.Send(new GetPublishedLegalDocumentsQuery("ar"), Ct)).Value);
    }

    internal static string PathFor(AdminLegalDocumentVersionResponse version) =>
        $"{Admin}/{version.DocumentType}/versions/{version.VersionId:D}";

    internal static async Task<AdminLegalDocumentVersionResponse> CreateAsync(HttpClient client, string documentType,
        Guid? sourceVersionId = null) =>
        await VersionAsync(await client.PostAsJsonAsync($"{Admin}/{documentType}/versions", new { sourceVersionId }, Ct),
            HttpStatusCode.Created);

    internal static async Task<AdminLegalDocumentVersionResponse> SaveAsync(HttpClient client,
        AdminLegalDocumentVersionResponse version, string title, string? changeSummary = null, string? htmlEn = null) =>
        await VersionAsync(await client.PutAsJsonAsync(PathFor(version), new
        {
            titleAr = "عنوان",
            titleEn = title,
            contentAr = "<p>المحتوى</p>",
            contentEn = htmlEn ?? $"<p>{title}</p>",
            changeSummary,
            version.RowVersion
        }, Ct));

    internal static Task<HttpResponseMessage> PublishAsync(HttpClient client, AdminLegalDocumentVersionResponse version) =>
        client.PostAsJsonAsync(PathFor(version) + "/publish", new { version.RowVersion }, Ct);

    internal static async Task<HttpResponseMessage> DeleteAsync(HttpClient client,
        AdminLegalDocumentVersionResponse version, string? header = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, PathFor(version));
        request.Headers.TryAddWithoutValidation("If-Match", header ?? $"\"{version.RowVersion}\"");
        return await client.SendAsync(request, Ct);
    }

    internal static async Task<HttpResponseMessage> ReadPublicAsync(HttpClient client, string documentType, string? language)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Public}/{documentType}");
        if (language is not null)
        {
            request.Headers.AcceptLanguage.ParseAdd(language);
        }
        return await client.SendAsync(request, Ct);
    }

    internal static async Task<AdminLegalDocumentVersionResponse> VersionAsync(HttpResponseMessage response,
        HttpStatusCode status = HttpStatusCode.OK)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == status, $"{response.StatusCode}: {text}");
            Assert.True(response.Headers.CacheControl?.NoStore);
            return (await response.Content.ReadFromJsonAsync<AdminLegalDocumentVersionResponse>(Ct))!;
        }
    }

    internal static async Task ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string? code = null)
    {
        using (response)
        {
            var message = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == status, $"{response.StatusCode}: {message}");
            Assert.True(response.Headers.CacheControl?.NoStore);
            if (code is not null)
            {
                using var json = JsonDocument.Parse(message);
                Assert.Contains(json.RootElement.GetProperty("errors").EnumerateArray(),
                    error => error.GetProperty("code").GetString() == code);
            }
        }
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, bool verifyNoStore = true)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
            if (verifyNoStore)
            {
                Assert.True(response.Headers.CacheControl?.NoStore);
            }
            return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        }
    }
}
