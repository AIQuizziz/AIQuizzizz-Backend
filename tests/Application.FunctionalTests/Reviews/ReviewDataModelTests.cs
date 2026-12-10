using Microsoft.EntityFrameworkCore;
using CleanArchitectureBase.Domain.Entities;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

public class ReviewDataModelTests : BaseTestFixture
{
    [Test]
    public async Task ShouldPersistReviewRowsAndSetting()
    {
        Guid userId = await RunAsDefaultUserAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(userId, 1);
        Question question = (await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id))).Single();
        DateTimeOffset due = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

        await AddAsync(new UserQuestionReview
        {
            UserId = userId,
            QuestionId = question.Id,
            State = ReviewState.Relearning,
            Step = 0,
            Stability = 1.5,
            Difficulty = 6.2,
            Due = due,
            LastReview = due.AddMinutes(-10),
            Reps = 3,
            Lapses = 1
        });
        Guid clientReviewId = Guid.NewGuid();
        await AddAsync(new ReviewLog
        {
            UserId = userId,
            QuestionId = question.Id,
            Rating = 3,
            StateBefore = ReviewState.New,
            StabilityAfter = 1.5,
            DifficultyAfter = 6.2,
            DueAfter = due,
            ReviewedAt = due.AddMinutes(-10),
            ClientReviewId = clientReviewId
        });
        await AddAsync(new UserReviewSetting { UserId = userId, NewCardsPerDay = 5 });

        UserQuestionReview? review = await FindAsync<UserQuestionReview>(userId, question.Id);
        ReviewLog log = (await QueryListAsync<ReviewLog>(q => q.Where(l => l.ClientReviewId == clientReviewId))).Single();
        UserReviewSetting? setting = await FindAsync<UserReviewSetting>(userId);

        review!.State.Should().Be(ReviewState.Relearning);
        review.Step.Should().Be(0);
        review.Stability.Should().Be(1.5);
        review.Difficulty.Should().Be(6.2);
        review.Due.Should().Be(due);
        review.Reps.Should().Be(3);
        review.Lapses.Should().Be(1);
        log.StateBefore.Should().Be(ReviewState.New);
        log.Rating.Should().Be(3);
        setting!.NewCardsPerDay.Should().Be(5);
        setting.MaxReviewsPerDay.Should().Be(200);
        setting.TimeZone.Should().Be("Asia/Ho_Chi_Minh");
    }

    [Test]
    public async Task DuplicateClientReviewId_IsRejectedByDatabase()
    {
        Guid userId = await RunAsDefaultUserAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(userId, 1);
        Question question = (await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id))).Single();
        Guid clientReviewId = Guid.NewGuid();
        ReviewLog first = NewLog(userId, question.Id, clientReviewId);
        ReviewLog second = NewLog(userId, question.Id, clientReviewId);

        await AddAsync(first);

        await FluentActions.Invoking(() => AddAsync(second)).Should().ThrowAsync<DbUpdateException>();
    }

    private static ReviewLog NewLog(Guid userId, Guid questionId, Guid clientReviewId)
    {
        return new ReviewLog
        {
            UserId = userId,
            QuestionId = questionId,
            Rating = 3,
            StateBefore = ReviewState.New,
            DueAfter = DateTimeOffset.UtcNow,
            ReviewedAt = DateTimeOffset.UtcNow,
            ClientReviewId = clientReviewId
        };
    }
}
