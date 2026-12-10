using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Fsrs;

public enum FsrsRating
{
    Again = 1,
    Hard = 2,
    Good = 3,
    Easy = 4
}

/// <summary>
/// Trạng thái FSRS của một thẻ. Thẻ mới (giống Card() của py-fsrs): Learning, bước 0, chưa có Stability/Difficulty.
/// </summary>
public sealed record FsrsCard(
    ReviewState State,
    int? Step,
    double? Stability,
    double? Difficulty,
    DateTimeOffset Due,
    DateTimeOffset? LastReview)
{
    public static FsrsCard New(DateTimeOffset now)
    {
        return new FsrsCard(ReviewState.Learning, 0, null, null, now, null);
    }
}
