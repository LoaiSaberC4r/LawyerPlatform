using BuildingBlock.Domain.Results;

namespace LawyerPlatform.Application.Abstractions.LegalDocuments;

public sealed record SanitizedLegalHtml(string Html, bool HasMeaningfulText);

public interface ILegalDocumentHtmlSanitizer
{
    Result<SanitizedLegalHtml> Sanitize(string html, CancellationToken cancellationToken);
}
