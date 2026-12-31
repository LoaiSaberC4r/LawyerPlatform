using LawyerPlatform.Domain.Reviews;

namespace LawyerPlatform.UnitTests.Reviews;

public sealed class LawyerReviewTests
{
    private static readonly DateTime Now = new(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void RatingAndCommentAreValidatedBeforePublication(int rating, bool valid)
    {
        var result = LawyerReview.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), rating,
            "  ", ReviewIdentityMode.Anonymous, "Any Name", Now);
        Assert.Equal(valid, result.IsSuccess);
        if (!valid) return;
        var review = result.Value;
        Assert.Null(review.Comment);
        Assert.Null(review.MaskedName);
        Assert.Equal(ReviewStatus.Published, review.Status);
        Assert.Equal(rating, review.Contribution);
        Assert.True(review.Edit(4, new string('x', 1001), ReviewIdentityMode.Anonymous, "name", Now).IsFailure);
        Assert.Equal(rating, review.Rating);
        Assert.True(review.Edit(3, null, (ReviewIdentityMode)99, "name", Now).IsFailure);
    }

    [Theory]
    [InlineData("  محمد   أحمد ", "محمد أ.")]
    [InlineData("Single", "Single")]
    [InlineData("Jane Marie Smith", "Jane S.")]
    [InlineData("test@example.test", null)]
    [InlineData("01012345678", null)]
    public void ApprovalSurvivesUnchangedTextAndEditingStopsExactlyAtOriginalDeadline(string name, string? masked)
    {
        var review = LawyerReview.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5,
            "  تعليق  ", ReviewIdentityMode.MaskedName, name, Now).Value;
        Assert.Equal(masked, review.MaskedName);
        Assert.Equal("تعليق", review.Comment);
        Assert.Equal(0, review.Contribution);
        Assert.True(review.Moderate(ModerationAction.Approve, Guid.NewGuid(), null, Now.AddMinutes(10)).IsSuccess);
        Assert.True(review.Edit(4, "تعليق", ReviewIdentityMode.Anonymous, name, Now.AddHours(2)).IsSuccess);
        Assert.Equal(4, review.Contribution);
        Assert.True(review.Edit(2, "Changed", ReviewIdentityMode.Anonymous, name, Now.AddHours(3).AddTicks(-1)).IsSuccess);
        Assert.Equal(ReviewStatus.PendingApproval, review.Status);
        foreach (var hour in new[] { 3, 4 })
            Assert.Equal("Review.EditWindowExpired",
                review.Edit(1, null, ReviewIdentityMode.Anonymous, name, Now.AddHours(hour)).Errors.Single().Code);
        Assert.Equal(Now.AddMinutes(10), review.FirstPublishedOnUtc);
        Assert.True(review.Delete(Now.AddDays(1)).IsSuccess);
        Assert.True(review.Moderate(ModerationAction.Approve, Guid.NewGuid(), null, Now.AddDays(2)).IsFailure);
    }

    [Theory]
    [InlineData(ModerationAction.Hide)]
    [InlineData(ModerationAction.Reject)]
    public void RemovingCommentCannotEvadeAnAdministrativeRestriction(ModerationAction action)
    {
        var review = LawyerReview.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2,
            action == ModerationAction.Hide ? null : "Comment", ReviewIdentityMode.Anonymous, "name", Now).Value;
        var actor = Guid.NewGuid();
        Assert.True(review.Moderate(action, actor, "  ", Now).IsFailure);
        Assert.True(review.Moderate(action, actor, "Spam", Now).IsSuccess);
        for (var n = 1; n <= 2; n++)
        {
            Assert.True(review.Edit(n, null, ReviewIdentityMode.Anonymous, "name", Now.AddMinutes(n)).IsSuccess);
            Assert.Equal(ReviewStatus.PendingApproval, review.Status);
            Assert.Equal(0, review.Contribution);
        }
        Assert.True(review.Moderate(ModerationAction.Approve, actor, null, Now.AddMinutes(5)).IsSuccess);
        Assert.Equal(2, review.Contribution);
    }
}
