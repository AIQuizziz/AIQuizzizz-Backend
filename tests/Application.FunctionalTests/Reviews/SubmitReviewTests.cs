using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.QuestionSets.Commands;
using CleanArchitectureBase.Application.Reviews.Commands;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using CleanArchitectureBase.Infrastructure.Data;
using FluentAssertions.Specialized;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

public class SubmitReviewTests : BaseTestFixture
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 11, 5, 0, 0, TimeSpan.Zero);

    private const string DraftFlashcard = "{\"v\":1,\"back\":{\"meanings\":[]}}";

    private static async Task<Question> FirstQuestion(QuestionSet set)
    {
        return (await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id).OrderBy(x => x.Order))).First();
    }

    private static Task<ReviewCardStateDto> Submit(Guid questionId, int rating, Guid? clientReviewId = null)
    {
        return SendAsync(new SubmitReviewCommand
        {
            QuestionId = questionId, Rating = rating, ClientReviewId = clientReviewId ?? Guid.NewGuid(), DurationMs = 1200
        });
    }

    private static async Task ShouldFailWith(Func<Task> action, string code)
    {
        ExceptionAssertions<ErrorCodeException> ex = await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(code);
    }

    [Test]
    public async Task FirstGood_CreatesLearningRowAndLog()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        Question question = await FirstQuestion(await ReviewTestData.CreateSetAsync(me, 1));

        ReviewCardStateDto result = await Submit(question.Id, 3);

        UserQuestionReview row = (await FindAsync<UserQuestionReview>(me, question.Id))!;
        row.State.Should().Be(ReviewState.Learning);
        row.Step.Should().Be(1);
        row.Due.Should().Be(Now.AddMinutes(10));
        row.Reps.Should().Be(1);
        row.Lapses.Should().Be(0);
        ReviewLog log = (await QueryListAsync<ReviewLog>(q => q.Where(l => l.UserId == me))).Single();
        log.StateBefore.Should().Be(ReviewState.New);
        log.Rating.Should().Be(3);
        log.DurationMs.Should().Be(1200);
        log.DueAfter.Should().Be(row.Due);
        result.State.Should().Be("Learning");
        result.Due.Should().Be(row.Due);
        result.Preview.GoodSeconds.Should().BeGreaterThan(0);
    }

    [Test]
    public async Task AgainOnReview_CountsLapseAndRelearns()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        Question question = await FirstQuestion(await ReviewTestData.CreateSetAsync(me, 1));
        await ReviewTestData.AddReviewAsync(me, question.Id, ReviewState.Review, Now.AddDays(-1), Now.AddDays(-10), stability: 10);

        await Submit(question.Id, 1);

        UserQuestionReview row = (await FindAsync<UserQuestionReview>(me, question.Id))!;
        row.State.Should().Be(ReviewState.Relearning);
        row.Lapses.Should().Be(1);
        row.Reps.Should().Be(2);
        row.Due.Should().Be(Now.AddMinutes(10));
        (await QueryListAsync<ReviewLog>(q => q.Where(l => l.UserId == me))).Single().StateBefore.Should().Be(ReviewState.Review);
    }

    [Test]
    public async Task SameClientReviewId_IsIdempotent()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        Question question = await FirstQuestion(await ReviewTestData.CreateSetAsync(me, 1));
        Guid clientReviewId = Guid.NewGuid();

        ReviewCardStateDto first = await Submit(question.Id, 3, clientReviewId);
        ReviewCardStateDto second = await Submit(question.Id, 3, clientReviewId);

        (await QueryListAsync<ReviewLog>(q => q.Where(l => l.UserId == me))).Should().ContainSingle();
        (await FindAsync<UserQuestionReview>(me, question.Id))!.Reps.Should().Be(1);
        second.State.Should().Be(first.State);
        second.Due.Should().Be(first.Due);
    }

    [Test]
    public async Task SameClientReviewId_Concurrent_KeepsOneReview()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        Question question = await FirstQuestion(await ReviewTestData.CreateSetAsync(me, 1));
        Guid clientReviewId = Guid.NewGuid();

        // Request thứ nhất: đã ghi lịch + log trong transaction chưa commit (kết nối riêng)
        DbContextOptions<ApplicationDbContext> options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(GetConnectionString()).Options;
        await using ApplicationDbContext firstRequest = new ApplicationDbContext(options);
        await using IDbContextTransaction transaction = await firstRequest.Database.BeginTransactionAsync();
        firstRequest.UserQuestionReviews.Add(new UserQuestionReview
        {
            UserId = me, QuestionId = question.Id, State = ReviewState.Learning, Step = 1, Stability = 2.3065,
            Difficulty = 2.1, Due = Now.AddMinutes(10), LastReview = Now, Reps = 1
        });
        firstRequest.ReviewLogs.Add(new ReviewLog
        {
            UserId = me, QuestionId = question.Id, Rating = 3, StateBefore = ReviewState.New, StabilityAfter = 2.3065,
            DifficultyAfter = 2.1, DueAfter = Now.AddMinutes(10), ReviewedAt = Now, ClientReviewId = clientReviewId
        });
        await firstRequest.SaveChangesAsync();

        // Request thứ hai (gửi lại): chưa thấy log kia, INSERT phải chờ khoá rồi gặp trùng khoá
        Task<ReviewCardStateDto> second = Submit(question.Id, 3, clientReviewId);
        await Task.Delay(1500);
        second.IsCompleted.Should().BeFalse("INSERT trùng khoá phải chờ transaction kia");
        await transaction.CommitAsync();

        ReviewCardStateDto result = await second;
        result.State.Should().Be("Learning");
        result.Due.Should().Be(Now.AddMinutes(10));
        (await QueryListAsync<ReviewLog>(q => q.Where(l => l.UserId == me))).Should().ContainSingle();
        (await FindAsync<UserQuestionReview>(me, question.Id))!.Reps.Should().Be(1);
    }

    [Test]
    public async Task Rejects_LostAccess_Deleted_Essay_Draft()
    {
        SetUtcNow(Now);
        Guid other = await RunAsDefaultUserAsync(1);
        QuestionSet privateOfOther = await ReviewTestData.CreateSetAsync(other, 1);
        Guid me = await RunAsUserWithPlanAsync();
        Question lost = await FirstQuestion(privateOfOther);
        UserQuestionReview kept = await ReviewTestData.AddReviewAsync(me, lost.Id, ReviewState.Review, Now.AddDays(-1));

        QuestionSet mine = await ReviewTestData.CreateSetAsync(me, 1);
        Question deleted = await FirstQuestion(mine);
        deleted.IsDeleted = true;
        await UpdateAsync(deleted);
        Question essay = await FirstQuestion(await ReviewTestData.CreateSetAsync(me, 1, kind: QuestionSetKind.Essay));
        Question draft = await ReviewTestData.AddQuestionAsync(mine, 1, QuestionType.LanguageFlashcard, DraftFlashcard);

        foreach (Guid id in new[] { lost.Id, deleted.Id, essay.Id, draft.Id })
        {
            await ShouldFailWith(() => Submit(id, 3), ErrorCodes.REVIEW_QUESTION_NOT_FOUND);
        }

        UserQuestionReview after = (await FindAsync<UserQuestionReview>(me, lost.Id))!;
        after.Due.Should().Be(kept.Due);
        after.Reps.Should().Be(kept.Reps);
        (await QueryListAsync<ReviewLog>(q => q.Where(l => l.UserId == me))).Should().BeEmpty();
    }

    [Test]
    public async Task Rejects_WithoutPlan()
    {
        Guid me = await RunAsUserWithPlanAsync(canLearn: false);
        Question question = await FirstQuestion(await ReviewTestData.CreateSetAsync(me, 1));

        await ShouldFailWith(() => Submit(question.Id, 3), ErrorCodes.PLAN_REQUIRE_PLAN);
    }

    [TestCase(0)]
    [TestCase(5)]
    public async Task Rejects_InvalidRating(int rating)
    {
        Guid me = await RunAsUserWithPlanAsync();
        Question question = await FirstQuestion(await ReviewTestData.CreateSetAsync(me, 1));

        await FluentActions.Invoking(() => Submit(question.Id, rating)).Should().ThrowAsync<ErrorCodeException>();
    }

    [Test]
    public async Task LearnReset_DoesNotTouchReviews()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        Question question = await FirstQuestion(set);
        await Submit(question.Id, 3);

        await SendAsync(new ResetQuestionSetHistoryCommand { QuestionSetId = set.Id });

        (await FindAsync<UserQuestionReview>(me, question.Id)).Should().NotBeNull();
    }
}
