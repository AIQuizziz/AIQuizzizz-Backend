using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using FluentAssertions.Specialized;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.QuestionFeedbacks;

/// <summary>Dựng dữ liệu và kiểm lỗi dùng chung cho các test đánh giá câu hỏi</summary>
public static class QuestionFeedbackTestHelpers
{
    public static async Task<(QuestionSet Set, Question Question)> CreateSetAsync(Guid userId,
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

        Question question = await AddQuestionAsync(set.Id, kind);
        return (set, question);
    }

    public static async Task<Question> AddQuestionAsync(Guid questionSetId, QuestionSetKind kind = QuestionSetKind.Quiz,
        string text = "Câu hỏi")
    {
        Question question = new Question
        {
            Id = Guid.NewGuid(),
            QuestionSetId = questionSetId,
            Type = kind == QuestionSetKind.Essay ? QuestionType.Essay : QuestionType.MultipleChoice,
            QuestionText = text,
            TextFormat = TextFormat.Markdown,
            DataJson = kind == QuestionSetKind.Essay ? "{}" : "{\"Answer\":\"A\"}"
        };
        await AddAsync(question);
        return question;
    }

    /// <summary>Sửa nội dung câu (DataJson) để interceptor tăng Version; trả về Version mới</summary>
    public static async Task<int> BumpVersionAsync(Guid questionId)
    {
        Question stored = (await FindAsync<Question>(questionId))!;
        int before = stored.Version;
        stored.DataJson = "{\"Answer\":\"B\"}";
        await UpdateAsync(stored);

        Question updated = (await FindAsync<Question>(questionId))!;
        updated.Version.Should().Be(before + 1);
        return updated.Version;
    }

    public static async Task ShouldRejectAsync(Func<Task> action, string errorCode)
    {
        ExceptionAssertions<ErrorCodeException> ex = await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(errorCode);
    }

    public static async Task ShouldBeInvalidAsync(Func<Task> action, string propertyName)
    {
        ExceptionAssertions<ErrorCodeException> ex = await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(ErrorCodes.COMMON_INVALID_MODEL);
        ex.Which.ValidationErrors.Keys.Should().Contain(k => k.StartsWith(propertyName));
    }
}
