using CleanArchitectureBase.Application.Reviews.Fsrs;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.UnitTests.Reviews;

/// <summary>Các ca lấy từ tests/test_basic.py của py-fsrs (FSRS-6, tham số mặc định)</summary>
[TestFixture]
public class FsrsSchedulerTests
{
    private static readonly DateTimeOffset Start = new DateTimeOffset(2022, 11, 29, 12, 30, 0, TimeSpan.Zero);

    [Test]
    public void RatingSequence_MatchesReferenceIntervals()
    {
        FsrsScheduler scheduler = new FsrsScheduler(enableFuzzing: false);
        FsrsRating[] ratings =
        {
            FsrsRating.Good, FsrsRating.Good, FsrsRating.Good, FsrsRating.Good, FsrsRating.Good, FsrsRating.Good,
            FsrsRating.Again, FsrsRating.Again,
            FsrsRating.Good, FsrsRating.Good, FsrsRating.Good, FsrsRating.Good, FsrsRating.Good
        };

        FsrsCard card = FsrsCard.New(Start);
        DateTimeOffset reviewAt = Start;
        List<int> intervals = new List<int>();
        foreach (FsrsRating rating in ratings)
        {
            card = scheduler.Review(card, rating, reviewAt);
            intervals.Add((card.Due - card.LastReview!.Value).Days);
            reviewAt = card.Due;
        }

        intervals.Should().Equal(0, 2, 11, 46, 163, 498, 0, 0, 2, 4, 7, 12, 21);
    }

    [Test]
    public void RepeatedEasy_DifficultyFloorsAtOne()
    {
        FsrsScheduler scheduler = new FsrsScheduler(enableFuzzing: false);
        FsrsCard card = FsrsCard.New(Start);

        for (int i = 0; i < 10; i++)
        {
            card = scheduler.Review(card, FsrsRating.Easy, Start.AddTicks(i * 10));
        }

        card.Difficulty.Should().Be(1.0);
    }

    [Test]
    public void MemoState_MatchesReference()
    {
        FsrsScheduler scheduler = new FsrsScheduler();
        FsrsRating[] ratings = { FsrsRating.Again, FsrsRating.Good, FsrsRating.Good, FsrsRating.Good, FsrsRating.Good, FsrsRating.Good };
        int[] gaps = { 0, 0, 1, 3, 8, 21 };

        FsrsCard card = FsrsCard.New(Start);
        DateTimeOffset reviewAt = Start;
        for (int i = 0; i < ratings.Length; i++)
        {
            reviewAt = reviewAt.AddDays(gaps[i]);
            card = scheduler.Review(card, ratings[i], reviewAt);
        }

        card.Stability!.Value.Should().BeApproximately(53.62691, 1e-4);
        card.Difficulty!.Value.Should().BeApproximately(6.3574867, 1e-4);
    }

    [Test]
    public void LearningSteps()
    {
        FsrsScheduler scheduler = new FsrsScheduler(enableFuzzing: false);

        FsrsCard again = scheduler.Review(FsrsCard.New(Start), FsrsRating.Again, Start);
        FsrsCard hard = scheduler.Review(FsrsCard.New(Start), FsrsRating.Hard, Start);
        FsrsCard good = scheduler.Review(FsrsCard.New(Start), FsrsRating.Good, Start);
        FsrsCard easy = scheduler.Review(FsrsCard.New(Start), FsrsRating.Easy, Start);

        (again.Due - Start).Should().Be(TimeSpan.FromMinutes(1));
        again.State.Should().Be(ReviewState.Learning);
        again.Step.Should().Be(0);
        (hard.Due - Start).Should().Be(TimeSpan.FromMinutes(5.5));
        (good.Due - Start).Should().Be(TimeSpan.FromMinutes(10));
        good.Step.Should().Be(1);
        easy.State.Should().Be(ReviewState.Review);
        easy.Step.Should().BeNull();
        (easy.Due - Start).Should().Be(TimeSpan.FromDays(8));
    }

    [Test]
    public void ReviewAgain_GoesToRelearningTenMinutes()
    {
        FsrsScheduler scheduler = new FsrsScheduler(enableFuzzing: false);
        FsrsCard card = new FsrsCard(ReviewState.Review, null, 10, 5, Start, Start.AddDays(-10));

        FsrsCard result = scheduler.Review(card, FsrsRating.Again, Start);

        result.State.Should().Be(ReviewState.Relearning);
        result.Step.Should().Be(0);
        (result.Due - Start).Should().Be(TimeSpan.FromMinutes(10));
    }

    [Test]
    public void Fuzz_StaysInsideRange()
    {
        FsrsCard card = new FsrsCard(ReviewState.Review, null, 30, 5, Start, Start.AddDays(-30));
        int baseDays = (int)new FsrsScheduler(enableFuzzing: false).PreviewInterval(card, FsrsRating.Good, Start).TotalDays;
        double delta = 1.0
                       + 0.15 * Math.Max(Math.Min(baseDays, 7.0) - 2.5, 0)
                       + 0.1 * Math.Max(Math.Min(baseDays, 20.0) - 7.0, 0)
                       + 0.05 * Math.Max(baseDays - 20.0, 0);
        int min = Math.Max(2, (int)Math.Round(baseDays - delta, MidpointRounding.ToEven));
        int max = Math.Min((int)Math.Round(baseDays + delta, MidpointRounding.ToEven), 36500);

        FsrsScheduler low = new FsrsScheduler(random: () => 0.0);
        FsrsScheduler high = new FsrsScheduler(random: () => 0.999999);

        baseDays.Should().BeGreaterThan(7);
        (low.Review(card, FsrsRating.Good, Start).Due - Start).Days.Should().Be(min);
        (high.Review(card, FsrsRating.Good, Start).Due - Start).Days.Should().Be(max);
        low.PreviewInterval(card, FsrsRating.Good, Start).TotalDays.Should().Be(baseDays);
        high.PreviewInterval(card, FsrsRating.Good, Start).TotalDays.Should().Be(baseDays);
    }
}
