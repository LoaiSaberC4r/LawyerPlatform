using LawyerPlatform.Application.Features.LegalAgreementAcceptances;

namespace LawyerPlatform.Api.Contracts.LegalDocuments;

public sealed record LegalAgreementAcceptanceItem(Guid VersionId, string? Language);

public sealed record AcceptCurrentLegalAgreementsRequest(IReadOnlyList<LegalAgreementAcceptanceItem?>? Agreements);

internal static class LegalAgreementAcceptanceContract
{
    public static IReadOnlyList<LegalAgreementAcceptanceInput?>? Map(
        IReadOnlyList<LegalAgreementAcceptanceItem?>? items) =>
        items?.Take(4).Select(item => item is null ? null : new LegalAgreementAcceptanceInput(item.VersionId, item.Language)).ToArray();
}
