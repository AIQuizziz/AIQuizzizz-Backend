using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.QuestionFeedbacks;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using FluentAssertions.Specialized;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.QuestionFeedbacks;

/// <summary>Lưu / đổi / bỏ đánh giá 👍/👎 của một người cho một câu hỏi</summary>
public class UpsertQuestionFeedbackTests : BaseTestFixture
{
    private static async Task<(QuestionSet Set, Question Question)> CreateSetAsync(Guid userId,
        QuestionSetKind kind = QuestionSetKind.Quiz,
        QuestionSetVisibilityMode visibility = QuestionSetVisibilityMode.Public)
    {
        QuestionSet set = new QuestionSet
        {
            Id = Guid.NewGuid(),
            Name = "Bộ câu hỏi",
            Kind = kind,
            CreatedBy = userId,
            VisibilityMode = visibility
        };
        await AddAsync(set);
        await AddAsync(new QuestionSetUser { UserId = userId, QuestionSetId = set.Id, ShareMode = QuestionSetUserShareMode.Owner });

        Question question = new Question
        {
            Id = Guid.NewGuid(),
            QuestionSetId = set.Id,
            Type = kind == QuestionSetKind.Essay ? QuestionType.Essay : QuestionType.MultipleChoice,
            QuestionText = "Câu hỏi",
            TextFormat = TextFormat.Markdown,
            DataJson = kind == QuestionSetKind.Essay ? "{}" : "{\"Answer\":\"A\"}"
        };
        await AddAsync(question);
        return (set, question);
    }

    private static async Task ShouldRejectAsync(Func<Task> action, string errorCode)
    {
        ExceptionAssertions<ErrorCodeException> ex = await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(errorCode);
    }

    private static async Task ShouldBeInvalidAsync(Func<Task> action, string propertyName)
    {
        ExceptionAssertions<ErrorCodeException> ex = await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(ErrorCodes.COMMON_INVALID_MODEL);
        ex.Which.ValidationErrors.Keys.Should().Contain(k => k.StartsWith(propertyName));
    }

    [Test]
    public async Task Upsert_Negative_SavesReasonsNoteAndVersion()
    {
        Guid userId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(userId);
        Question? stored = await FindAsync<Question>(quiz.Question.Id);

        QuestionFeedbackDto result = await SendAsync(new UpsertQuestionFeedbackCommand
        {
            QuestionId = quiz.Question.Id,
            IsPositive = false,
            Reasons = new List<string> { "wrong_answer", "typo", "typo" },
            Note = "  sai nghĩa  "
        });

        result.QuestionId.Should().Be(quiz.Question.Id);
        result.IsPositive.Should().BeFalse();
        result.Reasons.Should().Equal("wrong_answer", "typo");
        result.Note.Should().Be("sai nghĩa");
        result.QuestionVersion.Should().Be(stored!.Version);
        result.IsOutdated.Should().BeFalse();

        List<QuestionFeedback> rows = await QueryListAsync<QuestionFeedback>(q => q.Where(f => f.QuestionId == quiz.Question.Id));
        rows.Should().ContainSingle();
        rows[0].UserId.Should().Be(userId);
        rows[0].IsPositive.Should().BeFalse();
        rows[0].Reasons.Should().Equal("wrong_answer", "typo");
        rows[0].Note.Should().Be("sai nghĩa");
        rows[0].QuestionVersion.Should().Be(stored.Version);
    }

    [Test]
    public async Task Upsert_Twice_KeepsOneRow_PositiveClearsReasons()
    {
        Guid userId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(userId);

        await SendAsync(new UpsertQuestionFeedbackCommand
        {
            QuestionId = quiz.Question.Id,
            IsPositive = false,
            Reasons = new List<string> { "ambiguous" },
            Note = "mơ hồ"
        });
        QuestionFeedbackDto result = await SendAsync(new UpsertQuestionFeedbackCommand
        {
            QuestionId = quiz.Question.Id,
            IsPositive = true
        });

        result.IsPositive.Should().BeTrue();
        result.Reasons.Should().BeEmpty();
        result.Note.Should().BeNull();

        (await CountAsync<QuestionFeedback>()).Should().Be(1);
        List<QuestionFeedback> rows = await QueryListAsync<QuestionFeedback>(q => q);
        rows[0].UserId.Should().Be(userId);
        rows[0].IsPositive.Should().BeTrue();
        rows[0].Reasons.Should().BeEmpty();
        rows[0].Note.Should().BeNull();
    }

    [Test]
    public async Task Upsert_PublicSetViewer_Allowed()
    {
        Guid ownerId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(ownerId);
        Guid viewerId = await RunAsDefaultUserAsync(1);

        QuestionFeedbackDto result = await SendAsync(new UpsertQuestionFeedbackCommand
        {
            QuestionId = quiz.Question.Id,
            IsPositive = true
        });

        result.IsPositive.Should().BeTrue();
        List<QuestionFeedback> rows = await QueryListAsync<QuestionFeedback>(q => q);
        rows.Should().ContainSingle().Which.UserId.Should().Be(viewerId);
    }

    [Test]
    public async Task Upsert_PrivateSetStranger_Rejected()
    {
        Guid ownerId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(ownerId, visibility: QuestionSetVisibilityMode.Private);
        await RunAsDefaultUserAsync(1);

        await ShouldRejectAsync(() => SendAsync(new UpsertQuestionFeedbackCommand
        {
            QuestionId = quiz.Question.Id,
            IsPositive = true
        }), ErrorCodes.QUESTION_FEEDBACK_NOT_ALLOWED);

        (await CountAsync<QuestionFeedback>()).Should().Be(0);
    }

    [Test]
    public async Task Upsert_DeletedOrCopyOrEssay_Rejected()
    {
        Guid userId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(userId);

        Question deleted = new Question
        {
            Id = Guid.NewGuid(),
            QuestionSetId = quiz.Set.Id,
            Type = QuestionType.MultipleChoice,
            QuestionText = "Câu đã xoá",
            TextFormat = TextFormat.Markdown,
            DataJson = "{\"Answer\":\"A\"}",
            IsDeleted = true
        };
        await AddAsync(deleted);

        Question copy = new Question
        {
            Id = Guid.NewGuid(),
            QuestionSetId = null,
            SourceQuestionId = quiz.Question.Id,
            Type = QuestionType.MultipleChoice,
            QuestionText = "Câu bản sao trong bài thi",
            TextFormat = TextFormat.Markdown,
            DataJson = "{\"Answer\":\"A\"}"
        };
        await AddAsync(copy);

        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay);

        foreach (Guid questionId in new[] { deleted.Id, copy.Id, essay.Question.Id, Guid.NewGuid() })
        {
            await ShouldRejectAsync(() => SendAsync(new UpsertQuestionFeedbackCommand
            {
                QuestionId = questionId,
                IsPositive = true
            }), ErrorCodes.QUESTION_FEEDBACK_NOT_ALLOWED);
        }

        (await CountAsync<QuestionFeedback>()).Should().Be(0);
    }

    [Test]
    public async Task Upsert_InvalidInput_Rejected()
    {
        Guid userId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(userId);

        await ShouldBeInvalidAsync(() => SendAsync(new UpsertQuestionFeedbackCommand
        {
            QuestionId = quiz.Question.Id,
            IsPositive = false,
            Reasons = new List<string> { "bad" }
        }), nameof(UpsertQuestionFeedbackCommand.Reasons));

        await ShouldBeInvalidAsync(() => SendAsync(new UpsertQuestionFeedbackCommand
        {
            QuestionId = quiz.Question.Id,
            IsPositive = true,
            Reasons = new List<string> { QuestionFeedbackReasons.Typo }
        }), nameof(UpsertQuestionFeedbackCommand.Reasons));

        await ShouldBeInvalidAsync(() => SendAsync(new UpsertQuestionFeedbackCommand
        {
            QuestionId = quiz.Question.Id,
            IsPositive = false,
            Note = new string('a', 1001)
        }), nameof(UpsertQuestionFeedbackCommand.Note));

        (await CountAsync<QuestionFeedback>()).Should().Be(0);
    }

    [Test]
    public async Task Upsert_NegativeWithoutReasons_Allowed()
    {
        Guid userId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(userId);

        QuestionFeedbackDto result = await SendAsync(new UpsertQuestionFeedbackCommand
        {
            QuestionId = quiz.Question.Id,
            IsPositive = false,
            Reasons = null,
            Note = "   "
        });

        result.IsPositive.Should().BeFalse();
        result.Reasons.Should().BeEmpty();
        result.Note.Should().BeNull();
    }

    [Test]
    public async Task Delete_RemovesOwnRowOnly()
    {
        Guid ownerId = await RunAsDefaultUserAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(ownerId);
        await SendAsync(new UpsertQuestionFeedbackCommand { QuestionId = quiz.Question.Id, IsPositive = true });

        Guid otherId = await RunAsDefaultUserAsync(1);
        await SendAsync(new UpsertQuestionFeedbackCommand
        {
            QuestionId = quiz.Question.Id,
            IsPositive = false,
            Reasons = new List<string> { QuestionFeedbackReasons.BadTranslation }
        });

        await RunAsDefaultUserAsync();
        await SendAsync(new DeleteQuestionFeedbackCommand { QuestionId = quiz.Question.Id });

        List<QuestionFeedback> rows = await QueryListAsync<QuestionFeedback>(q => q);
        rows.Should().ContainSingle().Which.UserId.Should().Be(otherId);

        // Xoá khi chưa có dòng: không lỗi
        await SendAsync(new DeleteQuestionFeedbackCommand { QuestionId = quiz.Question.Id });
        (await CountAsync<QuestionFeedback>()).Should().Be(1);
    }
}
