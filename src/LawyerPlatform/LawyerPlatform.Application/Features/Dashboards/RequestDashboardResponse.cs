namespace LawyerPlatform.Application.Features.Dashboards;

public sealed record RequestDashboardResponse(
    long TotalRequests,
    long NewRequests,
    long UnderReviewRequests,
    long ApprovedRequests,
    long RejectedRequests,
    long CompletedRequests)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Reviews.LawyerReviewStatistics? ReviewStatistics { get; init; }
}
