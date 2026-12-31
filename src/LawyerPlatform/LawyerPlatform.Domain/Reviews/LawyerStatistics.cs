using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Consultations;

namespace LawyerPlatform.Domain.Reviews;

public sealed class LawyerStatistics
{
    private LawyerStatistics() { }
    internal LawyerStatistics(Guid lawyerProfileId, DateTime now)
    {
        LawyerProfileId = lawyerProfileId;
        UpdatedOnUtc = now;
    }

    public Guid LawyerProfileId { get; private set; }
    public long RatingSum { get; private set; }
    public long ReviewsCount { get; private set; }
    public decimal? AverageRating { get; private set; }
    public long FiveStarCount { get; private set; }
    public long FourStarCount { get; private set; }
    public long ThreeStarCount { get; private set; }
    public long TwoStarCount { get; private set; }
    public long OneStarCount { get; private set; }
    public long ConfirmedBookingsCount { get; private set; }
    public long CompletedConsultationsCount { get; private set; }
    public DateTime UpdatedOnUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public Result ChangeRating(int before, int after, DateTime now)
    {
        if (before is < 0 or > 5 || after is < 0 or > 5) return Result.Fail(ReviewErrors.InconsistentState);
        int Delta(int stars) => (after == stars ? 1 : 0) - (before == stars ? 1 : 0);
        var one = OneStarCount + Delta(1);
        var two = TwoStarCount + Delta(2);
        var three = ThreeStarCount + Delta(3);
        var four = FourStarCount + Delta(4);
        var five = FiveStarCount + Delta(5);
        var sum = RatingSum + after - before;
        var count = ReviewsCount - Delta(0);
        if (one < 0 || two < 0 || three < 0 || four < 0 || five < 0 ||
            count != one + two + three + four + five || sum != one + 2*two + 3*three + 4*four + 5*five)
            return Result.Fail(ReviewErrors.InconsistentState);

        (OneStarCount, TwoStarCount, ThreeStarCount, FourStarCount, FiveStarCount) = (one, two, three, four, five);
        RatingSum = sum;
        ReviewsCount = count;
        AverageRating = count == 0 ? null : (decimal)sum / count;
        UpdatedOnUtc = now;
        return Result.Ok();
    }

    public Result ChangeBooking(ConsultationRequestStatus before, ConsultationRequestStatus after, DateTime now)
    {
        static int Confirmed(ConsultationRequestStatus status) =>
            status is ConsultationRequestStatus.Approved or ConsultationRequestStatus.Completed ? 1 : 0;
        static int Completed(ConsultationRequestStatus status) => status == ConsultationRequestStatus.Completed ? 1 : 0;

        var confirmed = ConfirmedBookingsCount + Confirmed(after) - Confirmed(before);
        var completed = CompletedConsultationsCount + Completed(after) - Completed(before);
        if (completed < 0 || confirmed < completed) return Result.Fail(ReviewErrors.InconsistentState);
        if (confirmed != ConfirmedBookingsCount || completed != CompletedConsultationsCount)
        {
            ConfirmedBookingsCount = confirmed;
            CompletedConsultationsCount = completed;
            UpdatedOnUtc = now;
        }
        return Result.Ok();
    }
}
