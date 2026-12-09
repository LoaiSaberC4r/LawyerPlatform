using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Application.Features.AdminLegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;
using Microsoft.Extensions.Logging;

namespace LawyerPlatform.Application.Features.PublicLegalDocuments;

public sealed record GetPublishedLegalDocumentsQuery(string Language)
    : IQuery<IReadOnlyList<PublishedLegalDocumentSummaryResponse>>;

public sealed record GetPublishedLegalDocumentQuery(string DocumentType, string Language)
    : IQuery<PublishedLegalDocumentResponse>;

public sealed record PublishedLegalDocumentSummaryResponse(string DocumentType, Guid VersionId, int VersionNumber,
    string Title, string Language, DateTime PublishedOnUtc, DateTime EffectiveFromUtc);

public sealed record PublishedLegalDocumentResponse(string DocumentType, Guid VersionId, int VersionNumber,
    string Title, string Content, string Language, DateTime PublishedOnUtc, DateTime EffectiveFromUtc);

internal sealed partial class PublicLegalDocumentQueries(ILegalDocumentReadStore store, ICacheService cache,
    ILogger<PublicLegalDocumentQueries> logger)
    : IQueryHandler<GetPublishedLegalDocumentsQuery, IReadOnlyList<PublishedLegalDocumentSummaryResponse>>,
        IQueryHandler<GetPublishedLegalDocumentQuery, PublishedLegalDocumentResponse>
{
    public async Task<Result<IReadOnlyList<PublishedLegalDocumentSummaryResponse>>> Handle(
        GetPublishedLegalDocumentsQuery request, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<PublishedLegalDocumentSummaryResponse>>.Ok(
            await store.ListPublishedAsync(LegalDocumentCache.NormalizeLanguage(request.Language), cancellationToken));

    public async Task<Result<PublishedLegalDocumentResponse>> Handle(
        GetPublishedLegalDocumentQuery request, CancellationToken cancellationToken)
    {
        if (!LegalDocumentInput.TryParse<LegalDocumentType>(request.DocumentType, out var type))
        {
            return Result<PublishedLegalDocumentResponse>.Fail(LegalDocumentErrors.InvalidType);
        }

        var language = LegalDocumentCache.NormalizeLanguage(request.Language);
        var current = await store.GetCurrentAsync(type, language, cancellationToken);
        if (current is null)
        {
            return Result<PublishedLegalDocumentResponse>.Fail(LegalDocumentErrors.NotPublished);
        }

        var key = LegalDocumentCache.Key(type, current.VersionId, language);
        string? content = null;
        try
        {
            var cached = await cache.TryGetAsync<string>(key, cancellationToken);
            content = cached.found ? cached.value : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            CacheFailed(logger, "read", exception.GetType().Name);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (content is null)
        {
            content = await store.GetPublishedContentAsync(type, current.VersionId, language, cancellationToken);
            if (content is null)
            {
                return Result<PublishedLegalDocumentResponse>.Fail(LegalDocumentErrors.NotPublished);
            }

            try
            {
                await cache.SetAsync(key, content, LegalDocumentCache.Ttl, LegalDocumentCache.Tags(type.ToString()),
                    cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                CacheFailed(logger, "write", exception.GetType().Name);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Result<PublishedLegalDocumentResponse>.Ok(new(current.DocumentType, current.VersionId,
            current.VersionNumber, current.Title, content, language, current.PublishedOnUtc, current.EffectiveFromUtc));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Legal document cache {Operation} failed ({ExceptionType}).")]
    private static partial void CacheFailed(ILogger logger, string operation, string exceptionType);
}

internal static class LegalDocumentCache
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(15);

    public static string NormalizeLanguage(string? value) =>
        string.Equals(value, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "ar";

    public static string Key(LegalDocumentType type, Guid versionId, string language) =>
        $"avokatoo:legal-documents:v1:{type}:{versionId:D}:{language}";

    public static IEnumerable<string> Tags(string documentType) =>
        ["legal-documents", $"legal-documents:{documentType.ToLowerInvariant()}"];
}
