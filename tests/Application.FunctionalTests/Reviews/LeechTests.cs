using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Reviews.Commands;
using CleanArchitectureBase.Application.Reviews.Flags;
using CleanArchitectureBase.Application.Reviews.Queries;
using CleanArchitectureBase.Application.Reviews.Settings;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using FluentAssertions.Specialized;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

/// <summary>Đánh dấu leech khi chấm (Again lúc đang ở Review) và cài đặt ngưỡng leech</summary>
public class LeechTests : BaseTestFixture
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 11, 5, 0, 0, TimeSpan.Zero);

    private static Task<ReviewSettingDto> SetLeechSettings(int threshold, string action)
    {
        return SendAsync(new UpdateReviewSettingCommand
        {
            NewCardsPerDay = 20, MaxReviewsPerDay = 200, TimeZone = "UTC", LeechThreshold = threshold, LeechAction = action
        });
    }

    private static Task<ReviewCardStateDto> Again(Guid questionId)
    {
        return SendAsync(new SubmitReviewCommand { QuestionId = questionId, Rating = 1, ClientReviewId = Guid.NewGuid() });
    }

    /// <summary>Đặt thẻ về trạng thái Review đến hạn với số lần quên cho trước</summary>
    private static async Task SetReviewState(Guid userId, Guid questionId, int lapses)
    {
        UserQuestionReview row = (await FindAsync<UserQuestionReview>(userId, questionId))!;
        row.State = ReviewState.Review;
        row.Step = null;
        row.Due = Now.AddDays(-1);
        row.Lapses = lapses;
        await UpdateAsync(row);
    }

    private static async Task<(Guid Me, QuestionSet Set, Question Question)> StartAsync(int lapses, ReviewState state = ReviewState.Review)
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        Question question = (await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id))).Single();
        await ReviewTestData.AddReviewAsync(me, question.Id, state, Now.AddDays(-1), Now.AddDays(-10), stability: 10);
        await SetReviewState(me, question.Id, lapses);
        if (state != ReviewState.Review)
        {
            UserQuestionReview row = (await FindAsync<UserQuestionReview>(me, question.Id))!;
            row.State = state;
            row.Step = 0;
            await UpdateAsync(row);
        }

        return (me, set, question);
    }

    [Test]
    public async Task ReachingThreshold_MarksLeechAndAlerts()
    {
        (Guid me, _, Question question) = await StartAsync(lapses: 3);
        await SetLeechSettings(4, "TagOnly");

        ReviewCardStateDto first = await Again(question.Id);

        first.LeechAlert.Should().Be(4);
        first.Suspended.Should().BeFalse();
        UserQuestionFlag flag = (await FindAsync<UserQuestionFlag>(me, question.Id))!;
        flag.IsLeech.Should().BeTrue();
        flag.SuspendedAt.Should().BeNull();

        await SetReviewState(me, question.Id, 4);
        ReviewCardStateDto second = await Again(question.Id);

        (await FindAsync<UserQuestionReview>(me, question.Id))!.Lapses.Should().Be(5);
        second.LeechAlert.Should().BeNull();
        second.Suspended.Should().BeFalse();
    }

    [Test]
    public async Task SuspendAction_SuspendsCard()
    {
        (Guid me, QuestionSet set, Question question) = await StartAsync(lapses: 0);
        await SetLeechSettings(1, "Suspend");

        ReviewCardStateDto result = await Again(question.Id);

        result.LeechAlert.Should().Be(1);
        result.Suspended.Should().BeTrue();
        UserQuestionFlag flag = (await FindAsync<UserQuestionFlag>(me, question.Id))!;
        flag.IsLeech.Should().BeTrue();
        flag.SuspendedAt.Should().Be(Now);
        ReviewSessionDto session = await SendAsync(new GetReviewSessionQuery { Scope = "Set", Id = set.Id });
        session.Cards.Should().BeEmpty();
    }

    [Test]
    public async Task ClearedLeech_AlertsAgainAtNextStep()
    {
        (Guid me, _, Question question) = await StartAsync(lapses: 9);
        await SetLeechSettings(8, "TagOnly");

        ReviewCardStateDto at10 = await Again(question.Id);
        await SetReviewState(me, question.Id, 10);
        ReviewCardStateDto at11 = await Again(question.Id);
        await SetReviewState(me, question.Id, 11);
        ReviewCardStateDto at12 = await Again(question.Id);

        at10.LeechAlert.Should().BeNull();
        at11.LeechAlert.Should().BeNull();
        at12.LeechAlert.Should().Be(12);
        (await FindAsync<UserQuestionFlag>(me, question.Id))!.IsLeech.Should().BeTrue();
    }

    [TestCase(ReviewState.Learning)]
    [TestCase(ReviewState.Relearning)]
    public async Task AgainOnLearningCard_NoLeech(ReviewState state)
    {
        (Guid me, _, Question question) = await StartAsync(lapses: 0, state);
        await SetLeechSettings(1, "Suspend");

        ReviewCardStateDto result = await Again(question.Id);

        (await FindAsync<UserQuestionReview>(me, question.Id))!.Lapses.Should().Be(0);
        result.LeechAlert.Should().BeNull();
        result.Suspended.Should().BeFalse();
        (await FindAsync<UserQuestionFlag>(me, question.Id)).Should().BeNull();
    }

    [Test]
    public async Task AgainOnNewCard_NoLeech()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        Question question = (await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id))).Single();
        await SetLeechSettings(1, "Suspend");

        ReviewCardStateDto result = await Again(question.Id);

        (await FindAsync<UserQuestionReview>(me, question.Id))!.Lapses.Should().Be(0);
        result.LeechAlert.Should().BeNull();
        result.Suspended.Should().BeFalse();
        (await FindAsync<UserQuestionFlag>(me, question.Id)).Should().BeNull();
    }

    [Test]
    public async Task GradingFlaggedCard_StillGrades()
    {
        (Guid me, _, Question question) = await StartAsync(lapses: 0);
        await SendAsync(new UpdateReviewFlagsCommand { QuestionIds = new List<Guid> { question.Id }, Action = "Suspend" });

        ReviewCardStateDto result = await Again(question.Id);

        (await QueryListAsync<ReviewLog>(q => q.Where(l => l.UserId == me && l.QuestionId == question.Id))).Should().ContainSingle();
        (await FindAsync<UserQuestionReview>(me, question.Id))!.Lapses.Should().Be(1);
        result.LeechAlert.Should().BeNull();
        UserQuestionFlag flag = (await FindAsync<UserQuestionFlag>(me, question.Id))!;
        flag.SuspendedAt.Should().NotBeNull();
        flag.IsLeech.Should().BeFalse();
    }

    [Test]
    public async Task PutSettings_WithoutLeechFields_KeepsValues()
    {
        await RunAsDefaultUserAsync();
        ReviewSettingDto defaults = await SendAsync(new GetReviewSettingQuery());
        await SetLeechSettings(5, "Suspend");

        await SendAsync(new UpdateReviewSettingCommand { NewCardsPerDay = 7, MaxReviewsPerDay = 70, TimeZone = "UTC" });
        ReviewSettingDto result = await SendAsync(new GetReviewSettingQuery());

        defaults.LeechThreshold.Should().Be(8);
        defaults.LeechAction.Should().Be("TagOnly");
        result.NewCardsPerDay.Should().Be(7);
        result.MaxReviewsPerDay.Should().Be(70);
        result.LeechThreshold.Should().Be(5);
        result.LeechAction.Should().Be("Suspend");
    }

    [TestCase(0, null)]
    [TestCase(100, null)]
    [TestCase(null, "Delete")]
    [TestCase(null, "")]
    [TestCase(null, "99")]
    [TestCase(null, "1")]
    public async Task PutSettings_RejectsBadLeechValues(int? threshold, string? action)
    {
        await RunAsDefaultUserAsync();

        ExceptionAssertions<ErrorCodeException> ex = await FluentActions.Invoking(() => SendAsync(new UpdateReviewSettingCommand
            {
                NewCardsPerDay = 20, MaxReviewsPerDay = 200, TimeZone = "UTC", LeechThreshold = threshold, LeechAction = action
            }))
            .Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(ErrorCodes.COMMON_INVALID_MODEL);
    }

    [Test]
    public async Task PutSettings_LeechActionIsCaseInsensitive()
    {
        await RunAsDefaultUserAsync();

        ReviewSettingDto result = await SetLeechSettings(8, "suspend");

        result.LeechAction.Should().Be("Suspend");
    }
}
