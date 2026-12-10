using CleanArchitectureBase.Domain.Entities;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

/// <summary>Dữ liệu mẫu dùng chung cho test ôn tập</summary>
public static class ReviewTestData
{
    public const string MultipleChoiceJson =
        "[{\"Id\":\"11111111-1111-1111-1111-111111111111\",\"Text\":\"A\",\"IsAnswer\":true},{\"Id\":\"22222222-2222-2222-2222-222222222222\",\"Text\":\"B\",\"IsAnswer\":false}]";

    public static async Task<QuestionSet> CreateSetAsync(Guid ownerId, int questionCount,
        QuestionSetVisibilityMode visibility = QuestionSetVisibilityMode.Private,
        QuestionSetKind kind = QuestionSetKind.Quiz, string name = "Bộ ôn tập")
    {
        QuestionSet set = new QuestionSet
        {
            Id = Guid.NewGuid(),
            Name = name,
            Kind = kind,
            CreatedBy = ownerId,
            VisibilityMode = visibility,
            QuestionCount = questionCount
        };
        await AddAsync(set);
        await AddAsync(new QuestionSetUser { UserId = ownerId, QuestionSetId = set.Id, ShareMode = QuestionSetUserShareMode.Owner });

        for (int i = 0; i < questionCount; i++)
        {
            await AddQuestionAsync(set, i);
        }

        return set;
    }

    public static async Task<Question> AddQuestionAsync(QuestionSet set, int order,
        QuestionType type = QuestionType.MultipleChoice, string? dataJson = null)
    {
        Question question = new Question
        {
            Id = Guid.NewGuid(),
            QuestionSetId = set.Id,
            Type = set.Kind == QuestionSetKind.Essay ? QuestionType.Essay : type,
            QuestionText = $"Câu {order + 1}",
            TextFormat = TextFormat.PlainText,
            Order = order,
            DataJson = dataJson ?? (set.Kind == QuestionSetKind.Essay ? "{}" : MultipleChoiceJson)
        };
        await AddAsync(question);
        return question;
    }

    public static async Task<UserQuestionReview> AddReviewAsync(Guid userId, Guid questionId, ReviewState state,
        DateTimeOffset due, DateTimeOffset? lastReview = null, double stability = 5, double difficulty = 5, int? step = null)
    {
        UserQuestionReview review = new UserQuestionReview
        {
            UserId = userId,
            QuestionId = questionId,
            State = state,
            Step = step ?? (state == ReviewState.Review ? null : 0),
            Stability = stability,
            Difficulty = difficulty,
            Due = due,
            LastReview = lastReview ?? due.AddDays(-1),
            Reps = 1
        };
        await AddAsync(review);
        return review;
    }

    public static async Task AddLogAsync(Guid userId, Guid questionId, ReviewState stateBefore, DateTimeOffset reviewedAt)
    {
        await AddAsync(new ReviewLog
        {
            UserId = userId,
            QuestionId = questionId,
            Rating = 3,
            StateBefore = stateBefore,
            StabilityAfter = 1,
            DifficultyAfter = 5,
            DueAfter = reviewedAt.AddMinutes(10),
            ReviewedAt = reviewedAt,
            ClientReviewId = Guid.NewGuid()
        });
    }
}
