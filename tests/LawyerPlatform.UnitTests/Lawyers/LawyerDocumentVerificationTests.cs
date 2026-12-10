using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Lawyers;
using static LawyerPlatform.Domain.Lawyers.LawyerDocumentVerificationStatus;

namespace LawyerPlatform.UnitTests.Lawyers;

public sealed class LawyerDocumentVerificationTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Reviewer = Guid.NewGuid();
    private static readonly string[] Required = ["IdentityVerification", "ProfessionalMembership"];

    [Fact]
    public void ReviewIsPerFileAndTerminal()
    {
        var profile = CreateProfile();
        var identity = Add(profile, Required[0]);
        var member = Add(profile, Required[1]);
        Assert.Equal(PendingReview, identity.VerificationStatus);
        Assert.Null(identity.ReviewedByUserId);
        Assert.Null(identity.ReviewedOnUtc);
        Assert.Null(identity.RejectionReason);
        Assert.True(profile.SubmitForApproval(profile.UserAccountId, true, true, Now).IsSuccess);

        var verified = profile.ReviewDocument(identity.Id, Verified, Reviewer, Now, true).Value;
        Assert.Equal(identity.Id, verified.LawyerDocumentId);
        Assert.Equal(PendingReview, verified.PreviousStatus);
        Assert.Equal(Verified, verified.NewStatus);
        Assert.Equal(Reviewer, identity.ReviewedByUserId);
        Assert.Equal(Now, identity.ReviewedOnUtc);
        Assert.Null(identity.RejectionReason);

        var rejected = profile.ReviewDocument(member.Id, Rejected, Reviewer, Now, false, "  Please rescan.  ").Value;
        Assert.Equal("Please rescan.", member.RejectionReason);
        Assert.Equal(member.RejectionReason, rejected.RejectionReason);
        Assert.Equal(LawyerApprovalStatus.PendingApproval, profile.ApprovalStatus);
        foreach (var final in new[] { identity, member })
        {
            foreach (var decision in Enum.GetValues<LawyerDocumentVerificationStatus>())
            {
                HasCode(profile.ReviewDocument(final.Id, decision, Reviewer, Now, true), "LawyerDocument.AlreadyReviewed");
            }
        }
    }

    [Fact]
    public void ReviewChecksOwnershipStateActorTimeAvailabilityAndReason()
    {
        var profile = CreateProfile();
        var identity = Add(profile, Required[0]);
        var deleted = Add(profile, Required[0]);
        Assert.True(profile.RemoveDocument(deleted.Id, Required, new HashSet<Guid>(), Now).IsSuccess);
        HasCode(profile.ReviewDocument(identity.Id, Verified, Reviewer, Now, true), "LawyerDocument.ReviewNotAllowed");
        Assert.True(profile.SubmitForApproval(profile.UserAccountId, true, true, Now).IsSuccess);
        HasCode(profile.ReviewDocument(deleted.Id, Verified, Reviewer, Now, true), "Lawyer.DocumentNotFound");
        HasCode(profile.ReviewDocument(Guid.NewGuid(), Verified, Reviewer, Now, true), "Lawyer.DocumentNotFound");
        HasCode(profile.ReviewDocument(identity.Id, Verified, profile.UserAccountId, Now, true), "LawyerDocument.ReviewNotAllowed");
        HasCode(profile.ReviewDocument(identity.Id, Verified, Guid.Empty, Now, true), "LawyerDocument.InvalidVerificationStatus");
        HasCode(profile.ReviewDocument(identity.Id, Verified, Reviewer, DateTime.SpecifyKind(Now, DateTimeKind.Unspecified), true),
            "LawyerDocument.InvalidVerificationStatus");
        HasCode(profile.ReviewDocument(identity.Id, PendingReview, Reviewer, Now, true), "LawyerDocument.InvalidVerificationStatus");
        HasCode(profile.ReviewDocument(identity.Id, Verified, Reviewer, Now, true, "Unexpected"), "LawyerDocument.InvalidVerificationStatus");
        HasCode(profile.ReviewDocument(identity.Id, Verified, Reviewer, Now, false), "LawyerDocument.FileUnavailable");
        HasCode(profile.ReviewDocument(identity.Id, Rejected, Reviewer, Now, false, " \t\u00a0 "), "LawyerDocument.RejectionReasonRequired");
        HasCode(profile.ReviewDocument(identity.Id, Rejected, Reviewer, Now, false, new string('a', 1001)),
            "LawyerDocument.RejectionReasonTooLong");
        Assert.True(profile.RequestChanges(Reviewer, "Replace the current scan.", Now).IsSuccess);
        HasCode(profile.ReviewDocument(identity.Id, Verified, Reviewer, Now, true), "LawyerDocument.ReviewNotAllowed");
        Assert.True(profile.SubmitForApproval(profile.UserAccountId, true, true, Now).IsSuccess);
        Assert.True(profile.Reject(Reviewer, "Application closed.", Now).IsSuccess);
        HasCode(profile.ReviewDocument(identity.Id, Verified, Reviewer, Now, true), "LawyerDocument.ReviewNotAllowed");
        Assert.Equal(PendingReview, identity.VerificationStatus);
    }

    [Fact]
    public void InitialApprovalRequiresAllActiveEvidenceAndApprovedDeletionRequiresATrustedReplacement()
    {
        var profile = CreateProfile();
        var identity = Add(profile, Required[0]);
        var member = Add(profile, Required[1]);
        var sibling = Add(profile, "identityverification");
        var available = new HashSet<Guid> { identity.Id, member.Id, sibling.Id };
        Assert.True(profile.SubmitForApproval(profile.UserAccountId, true, true, Now).IsSuccess);
        Assert.True(profile.ReviewDocument(identity.Id, Verified, Reviewer, Now, true).IsSuccess);
        Assert.True(profile.ReviewDocument(member.Id, Verified, Reviewer, Now, true).IsSuccess);
        HasCode(profile.Approve(Reviewer, true, Required, available, Now), "Lawyer.DocumentsNotFullyVerified");
        Assert.True(profile.ReviewDocument(sibling.Id, Rejected, Reviewer, Now, true, "Unreadable.").IsSuccess);
        HasCode(profile.Approve(Reviewer, true, Required, available, Now), "Lawyer.DocumentsNotFullyVerified");
        Assert.True(profile.RequestChanges(Reviewer, "Remove the unreadable copy.", Now).IsSuccess);
        Assert.True(profile.RemoveDocument(sibling.Id, Required, available, Now).IsSuccess);
        Assert.True(profile.SubmitForApproval(profile.UserAccountId, true, true, Now).IsSuccess);
        HasCode(profile.Approve(Reviewer, true, [], available, Now), "Lawyer.DocumentsNotFullyVerified");
        HasCode(profile.Approve(Reviewer, true, Required, new HashSet<Guid> { identity.Id }, Now), "Lawyer.DocumentsNotFullyVerified");
        Assert.True(profile.Approve(Reviewer, true, Required, available, Now).IsSuccess);

        var replacement = Add(profile, "identityverification");
        available.Add(replacement.Id);
        HasCode(profile.RemoveDocument(identity.Id, Required, available, Now), "LawyerDocument.VerifiedReplacementRequired");
        Assert.True(profile.ReviewDocument(replacement.Id, Verified, Reviewer, Now, true).IsSuccess);
        available.Remove(replacement.Id);
        HasCode(profile.RemoveDocument(identity.Id, Required, available, Now), "LawyerDocument.VerifiedReplacementRequired");
        available.Add(replacement.Id);
        Assert.True(profile.RemoveDocument(identity.Id, Required, available, Now).IsSuccess);
        Assert.Equal(LawyerApprovalStatus.Approved, profile.ApprovalStatus);
    }

    [Fact]
    public void SummaryUsesAvailabilityBeforeReviewStateAndReportsCaseInsensitiveRequiredTypes()
    {
        var identity = new StoredVerificationDocument(Guid.NewGuid(), "identityverification", "identity", Verified);
        var membership = new StoredVerificationDocument(Guid.NewGuid(), Required[1], "member", Rejected);
        var supplemental = new StoredVerificationDocument(Guid.NewGuid(), "Supplemental", "extra", LegacyUnreviewed);
        StoredVerificationDocument[] documents = [identity, membership, supplemental];
        var available = new HashSet<Guid> { identity.Id };
        var snapshot = new LawyerDocumentAvailabilitySnapshot(documents, available);

        Assert.Equal("ConfigurationUnavailable", snapshot.CalculateVerification([]).Status);
        var missing = snapshot.CalculateVerification([.. Required, "identityverification"]);
        Assert.Equal("MissingDocuments", missing.Status);
        Assert.Equal([Required[1]], missing.MissingDocumentTypes);
        Assert.Equal(2, missing.UnavailableDocuments);
        Assert.Equal(3, missing.TotalDocuments);
        Assert.Equal(1, missing.VerifiedDocuments);
        Assert.Equal(1, missing.RejectedDocuments);
        Assert.Equal(1, missing.LegacyUnreviewedDocuments);
        Assert.Equal(2, missing.Requirements.Count);
        Assert.True(missing.Requirements[0].IsSatisfied);
        Assert.False(missing.Requirements[1].IsSatisfied);

        available.Add(membership.Id);
        Assert.Empty(snapshot.CalculateVerification(Required).MissingDocumentTypes);
        Assert.Equal("MissingDocuments", snapshot.CalculateVerification(Required).Status);
        available.Add(supplemental.Id);
        Assert.Equal("ActionRequired", snapshot.CalculateVerification(Required).Status);
        documents[1] = membership with { Status = Verified };
        Assert.Equal("PendingReview", snapshot.CalculateVerification(Required).Status);
        documents[2] = supplemental with { Status = Verified };
        Assert.True(snapshot.CalculateVerification(Required).IsFullyVerified);
    }

    private static LawyerProfile CreateProfile()
    {
        var account = UserAccount.CreateLawyer("review.test", "REVIEW.TEST", "review@example.test", "REVIEW@EXAMPLE.TEST",
            "01000000001", "hash", Now).Value;
        return LawyerProfile.Create(account, "Verification Test Lawyer").Value;
    }

    private static LawyerDocument Add(LawyerProfile profile, string type)
        => profile.AddDocument(type, $"docs/{Guid.NewGuid():N}.pdf", "file.pdf", "application/pdf", 10, Now).Value;

    private static void HasCode(Result result, string code)
        => Assert.Equal(code, Assert.Single(result.Errors).Code);

    private static void HasCode<T>(Result<T> result, string code)
        => Assert.Equal(code, Assert.Single(result.Errors).Code);
}
