using CleanArchitectureBase.Application.QuestionFeedbacks;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using static CleanArchitectureBase.Application.Command.UnitTests.QuestionFeedbacks.QuestionFeedbackTestHelpers;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.QuestionFeedbacks;

/// <summary>Truy vấn đánh giá của mình và tổng hợp "chưa xử lý" cho chủ bộ</summary>
public class QuestionFeedbackQueryTests : BaseTestFixture
{
    private static Task<QuestionFeedbackDto> RateAsync(Guid questionId, bool isPositive)
    {
        return SendAsync(new UpsertQuestionFeedbackCommand
        {
            QuestionId = questionId,
            IsPositive = isPositive
        });
    }

    [Test]
    public async Task Mine_ReturnsOnlyOwnRows_WithOutdatedFlag()
    {
        Guid ownerId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(ownerId);
        Question a = quiz.Question;
        Question b = await AddQuestionAsync(quiz.Set.Id, text: "Câu B");
        Question c = await AddQuestionAsync(quiz.Set.Id, text: "Câu C");

        await RunAsDefaultUserAsync(1);
        await RateAsync(a.Id, false);
        await RateAsync(b.Id, true);

        await RunAsDefaultUserAsync(2);
        await RateAsync(a.Id, true);

        await BumpVersionAsync(a.Id);

        await RunAsDefaultUserAsync(1);
        List<QuestionFeedbackDto> mine = await SendAsync(new GetMyQuestionFeedbackQuery
        {
            QuestionIds = new List<Guid> { a.Id, b.Id, c.Id }
        });

        mine.Should().HaveCount(2);
        mine.Single(f => f.QuestionId == a.Id).IsOutdated.Should().BeTrue();
        mine.Single(f => f.QuestionId == a.Id).IsPositive.Should().BeFalse();
        mine.Single(f => f.QuestionId == b.Id).IsOutdated.Should().BeFalse();
        mine.Should().NotContain(f => f.QuestionId == c.Id);
    }

    [Test]
    public async Task Mine_TooManyIds_Rejected()
    {
        await RunAsDefaultUserAsync();

        await ShouldBeInvalidAsync(() => SendAsync(new GetMyQuestionFeedbackQuery
        {
            QuestionIds = Enumerable.Range(0, 501).Select(_ => Guid.NewGuid()).ToList()
        }), nameof(GetMyQuestionFeedbackQuery.QuestionIds));
    }

    [Test]
    public async Task Summary_CountsOpenOnly_ForEditor()
    {
        Guid ownerId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(ownerId);
        Question a = quiz.Question;
        Question b = await AddQuestionAsync(quiz.Set.Id, text: "Câu B");
        Question c = await AddQuestionAsync(quiz.Set.Id, text: "Câu C");

        await RunAsDefaultUserAsync(1);
        await RateAsync(a.Id, false);
        await RateAsync(b.Id, true);
        await RateAsync(c.Id, false);

        await RunAsDefaultUserAsync(2);
        await RateAsync(a.Id, false);

        // C bị sửa sau khi chấm: không còn tính là chưa xử lý
        await BumpVersionAsync(c.Id);

        await RunAsDefaultUserAsync();
        List<QuestionFeedbackSummaryDto> summary = await SendAsync(new GetQuestionSetFeedbackSummaryQuery
        {
            QuestionSetId = quiz.Set.Id
        });

        summary.Should().HaveCount(2);
        QuestionFeedbackSummaryDto rowA = summary.Single(s => s.QuestionId == a.Id);
        rowA.OpenDown.Should().Be(2);
        rowA.OpenUp.Should().Be(0);
        QuestionFeedbackSummaryDto rowB = summary.Single(s => s.QuestionId == b.Id);
        rowB.OpenDown.Should().Be(0);
        rowB.OpenUp.Should().Be(1);
    }

    [Test]
    public async Task Summary_NonEditor_Rejected()
    {
        Guid ownerId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(ownerId);

        await RunAsDefaultUserAsync(1);
        await RateAsync(quiz.Question.Id, false);

        await ShouldRejectAsync(() => SendAsync(new GetQuestionSetFeedbackSummaryQuery
        {
            QuestionSetId = quiz.Set.Id
        }), ErrorCodes.QUESTION_FEEDBACK_NOT_ALLOWED);
    }

    [Test]
    public async Task Summary_ExcludesDeletedQuestions()
    {
        Guid ownerId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(ownerId);
        Question a = quiz.Question;
        Question b = await AddQuestionAsync(quiz.Set.Id, text: "Câu B");

        await RunAsDefaultUserAsync(1);
        await RateAsync(a.Id, false);
        await RateAsync(b.Id, false);

        Question stored = (await FindAsync<Question>(b.Id))!;
        stored.IsDeleted = true;
        await UpdateAsync(stored);

        await RunAsDefaultUserAsync();
        List<QuestionFeedbackSummaryDto> summary = await SendAsync(new GetQuestionSetFeedbackSummaryQuery
        {
            QuestionSetId = quiz.Set.Id
        });

        summary.Should().ContainSingle().Which.QuestionId.Should().Be(a.Id);
    }
}
