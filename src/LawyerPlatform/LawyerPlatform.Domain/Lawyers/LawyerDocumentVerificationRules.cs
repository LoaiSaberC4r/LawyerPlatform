namespace LawyerPlatform.Domain.Lawyers;

public sealed record LawyerDocumentVerificationEvidence(
    string DocumentType,
    LawyerDocumentVerificationStatus Status,
    bool IsAvailable)
{
    public bool IsVerifiedAndAvailable => Status == LawyerDocumentVerificationStatus.Verified && IsAvailable;
}

public static class LawyerDocumentVerificationRules
{
    public const int MaximumRejectionReasonLength = 1000;

    public static bool IsFullyVerified(
        IReadOnlyCollection<string> requiredTypes,
        IReadOnlyCollection<LawyerDocumentVerificationEvidence> activeFiles)
        => requiredTypes.Count > 0 &&
           activeFiles.All(file => file.IsVerifiedAndAvailable) &&
           requiredTypes.All(type => activeFiles.Any(file =>
               string.Equals(type, file.DocumentType, StringComparison.OrdinalIgnoreCase)));

    internal static bool IsTrustedReplacementFor(LawyerDocument candidate, LawyerDocument removed)
        => candidate.Id != removed.Id && !candidate.IsDeleted &&
           string.Equals(candidate.DocumentType, removed.DocumentType, StringComparison.OrdinalIgnoreCase) &&
           (candidate.VerificationStatus == LawyerDocumentVerificationStatus.Verified ||
            removed.VerificationStatus == LawyerDocumentVerificationStatus.LegacyUnreviewed &&
            candidate.VerificationStatus == LawyerDocumentVerificationStatus.LegacyUnreviewed);
}
