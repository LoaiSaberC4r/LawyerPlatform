using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Domain.Lawyers;

namespace LawyerPlatform.Application.Features.Lawyers.Common;

internal sealed record StoredVerificationDocument(
    Guid Id,
    string DocumentType,
    string StorageKey,
    LawyerDocumentVerificationStatus Status);

internal sealed class LawyerDocumentAvailabilitySnapshot(
    IReadOnlyList<StoredVerificationDocument> documents,
    IReadOnlySet<Guid> availableIds)
{
    public IReadOnlySet<Guid> AvailableIds => availableIds;

    public IReadOnlyCollection<string> AvailableTypes => documents
        .Where(document => availableIds.Contains(document.Id))
        .Select(document => document.DocumentType)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public LawyerDocumentVerificationResponse CalculateVerification(IReadOnlyCollection<string> configuredTypes)
    {
        var types = configuredTypes.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var evidence = documents.Select(document => new LawyerDocumentVerificationEvidence(
            document.DocumentType, document.Status, availableIds.Contains(document.Id))).ToArray();
        var byType = evidence.ToLookup(file => file.DocumentType, StringComparer.OrdinalIgnoreCase);
        var missing = types.Where(type => !byType[type].Any(file => file.IsAvailable)).ToArray();
        var unavailable = evidence.Count(file => !file.IsAvailable);
        var counts = CountStatuses(evidence);
        var isFullyVerified = LawyerDocumentVerificationRules.IsFullyVerified(types, evidence);

        var status = types.Length == 0 ? "ConfigurationUnavailable"
            : missing.Length > 0 || unavailable > 0 ? "MissingDocuments"
            : counts.Rejected > 0 ? "ActionRequired"
            : isFullyVerified ? "FullyVerified"
            : "PendingReview";

        var requirements = types.Select(type =>
        {
            var files = byType[type].ToArray();
            var typeCounts = CountStatuses(files);
            return new LawyerDocumentVerificationRequirementResponse(
                type, files.Length, typeCounts.Verified, typeCounts.Pending, typeCounts.Rejected, typeCounts.Legacy,
                files.Length > 0 && files.All(file => file.IsVerifiedAndAvailable));
        }).ToArray();

        return new LawyerDocumentVerificationResponse(
            status, isFullyVerified, evidence.Length, counts.Verified, counts.Pending, counts.Rejected, counts.Legacy,
            unavailable, missing, requirements);
    }

    private static (int Verified, int Pending, int Rejected, int Legacy) CountStatuses(
        IReadOnlyCollection<LawyerDocumentVerificationEvidence> files)
        => (files.Count(file => file.Status == LawyerDocumentVerificationStatus.Verified),
            files.Count(file => file.Status == LawyerDocumentVerificationStatus.PendingReview),
            files.Count(file => file.Status == LawyerDocumentVerificationStatus.Rejected),
            files.Count(file => file.Status == LawyerDocumentVerificationStatus.LegacyUnreviewed));
}

internal static class LawyerDocumentVerificationCalculator
{
    public static async Task<LawyerDocumentAvailabilitySnapshot> CheckAvailabilityAsync(
        IReadOnlyList<StoredVerificationDocument> documents,
        IStoredFileAvailability storedFileAvailability,
        CancellationToken cancellationToken)
    {
        var availableIds = new HashSet<Guid>();
        var availabilityByKey = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            if (!availabilityByKey.TryGetValue(document.StorageKey, out var available))
            {
                available = await storedFileAvailability.ExistsAsync(document.StorageKey, cancellationToken);
                availabilityByKey.Add(document.StorageKey, available);
            }

            if (available)
            {
                availableIds.Add(document.Id);
            }
        }

        return new LawyerDocumentAvailabilitySnapshot(documents, availableIds);
    }
}
