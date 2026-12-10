using System.Reflection;
using LawyerPlatform.Domain.Lawyers;

namespace LawyerPlatform.IntegrationTests;

// Existing eligibility, consultation and export tests use lawyers approved before document review was introduced.
internal static class LegacyLawyerFixture
{
    internal static void Approve(LawyerProfile profile, Guid actorId, DateTime nowUtc)
    {
        Assert.Equal(LawyerApprovalStatus.PendingApproval, profile.ApprovalStatus);
        typeof(LawyerProfile).GetMethod("TransitionTo", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(profile, [LawyerApprovalStatus.Approved, actorId, null, nowUtc]);
        typeof(LawyerProfile).GetProperty(nameof(LawyerProfile.ApprovedByUserId))!.SetValue(profile, actorId);
        typeof(LawyerProfile).GetProperty(nameof(LawyerProfile.ApprovedOnUtc))!.SetValue(profile, nowUtc);
        foreach (var document in profile.Documents)
        {
            typeof(LawyerDocument).GetProperty(nameof(LawyerDocument.VerificationStatus))!
                .SetValue(document, LawyerDocumentVerificationStatus.LegacyUnreviewed);
        }
    }
}
